using EOSExt.SecuritySensor.Definition;
using ExtraObjectiveSetup.Utils;
using Il2CppInterop.Runtime.Attributes;
using SNetwork;
using UnityEngine;

namespace EOSExt.SecuritySensor.Component
{
    internal struct SensorOccupancyTracker
    {
        public bool IsInside { get; private set; }
        public bool NeedsRecallBaseline { get; private set; }
        public int ArmedRecallSequence { get; private set; }

        public void OnGroupDisabled()
        {
            IsInside = false;
            NeedsRecallBaseline = false;
        }

        public void OnGroupEnabled(bool isRecall, int recallSequence)
        {
            if (isRecall)
            {
                ArmRecallBaselineOnce(recallSequence);
                return;
            }

            // Re-enabling after a disable should fire immediately if the player is still inside.
            IsInside = false;
            NeedsRecallBaseline = false;
        }

        public void OnRecallDone(bool groupEnabled, int recallSequence)
        {
            if (!groupEnabled)
            {
                IsInside = false;
                NeedsRecallBaseline = false;
                return;
            }

            ArmRecallBaselineOnce(recallSequence);
        }

        private void ArmRecallBaselineOnce(int recallSequence)
        {
            // Prevent a late async recall snapshot for the same recall cycle from re-arming
            // baseline sampling after the player already consumed it.
            if (recallSequence > 0 && ArmedRecallSequence == recallSequence)
            {
                return;
            }

            ArmedRecallSequence = recallSequence;
            IsInside = false;
            NeedsRecallBaseline = true;
        }

        /// <summary>
        /// Evaluates one local player sample.
        /// Returns true iff this sample should fire a sensor trigger.
        /// </summary>
        public bool Evaluate(bool hasPlayer, bool inRange, bool alive, bool isBot)
        {
            // A missing player gives no position to sample. Keep the last observed state.
            if (!hasPlayer) return false;

            if (NeedsRecallBaseline)
            {
                IsInside = inRange;
                NeedsRecallBaseline = false;
                return false;
            }

            if (!inRange)
            {
                IsInside = false;
                return false;
            }

            // Already inside (including staying in place after going downed and being revived).
            if (IsInside) return false;

            if (!alive || isBot) return false;

            IsInside = true;
            return true;
        }
    }

    public class SensorCollider : MonoBehaviour
    {
        public static float CHECK_INTERVAL { get; } = 0.1f;

        private float nextCheckTime = float.NaN;

        private SensorSettings settings;

        private Vector3 Position => gameObject.transform.position;

        private SensorOccupancyTracker occupancy;

        public SensorGroup Parent { get; internal set; }

        [HideFromIl2Cpp]
        internal void Setup(SensorSettings sensorSettings, SensorGroup parent)
        {
            this.settings = sensorSettings;
            this.Parent = parent;
        }

        [HideFromIl2Cpp]
        internal void OnGroupStateApplied(ActiveState state, bool isRecall, int recallSequence)
        {
            if (state != ActiveState.ENABLED)
            {
                occupancy.OnGroupDisabled();
                nextCheckTime = float.NaN;
                enabled = false;
                return;
            }

            occupancy.OnGroupEnabled(isRecall, recallSequence);
            nextCheckTime = float.NaN;
            enabled = true;
        }

        [HideFromIl2Cpp]
        internal void OnRecallDone(bool groupEnabled, int recallSequence)
        {
            occupancy.OnRecallDone(groupEnabled, recallSequence);
            nextCheckTime = float.NaN;
            enabled = groupEnabled;
        }

        [HideFromIl2Cpp]
        private static bool IsLocalPlayerBot()
        {
            return SNet.HasLocalPlayer && SNet.LocalPlayer != null && SNet.LocalPlayer.IsBot;
        }

        void Update()
        {
            if (GameStateManager.CurrentStateName != eGameStateName.InLevel) return;
            if (Parent == null || settings == null) return;

            if (!float.IsNaN(nextCheckTime) && Clock.Time < nextCheckTime) return;
            nextCheckTime = Clock.Time + CHECK_INTERVAL;
            if (!Parent.IsLocallyEnabled) return;

            bool hasPlayer = LocalPlayer.TryGetAgent(out var player) && player != null;
            if (!hasPlayer)
            {
                occupancy.Evaluate(false, false, false, false);
                return;
            }

            bool inRange = (Position - player.Position).magnitude < settings.Radius;
            if (occupancy.Evaluate(true, inRange, player.Alive, IsLocalPlayerBot()))
            {
                SecuritySensorManager.RequestTrigger(Parent.SensorGroupIndex, Parent.CurrentEpoch);
            }
        }

        void OnDestroy()
        {
            Parent = null;
            settings = null;
        }
    }
}
