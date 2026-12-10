using System.Collections.Generic;
using AmorLib.Events;
using ExtraObjectiveSetup.BaseClasses;
using ExtraObjectiveSetup.Utils;
using GTFO.API;
using EOSExt.SecuritySensor.Definition;
using GameData;
using ExtraObjectiveSetup.ExtendedWardenEvents;
using SNetwork;

namespace EOSExt.SecuritySensor
{
    public enum SensorEventType
    {
        ToggleSensorGroupState = 400,
        ToggleAllSensorGroups = 401,
    }

    public sealed class SecuritySensorManager : GenericExpeditionDefinitionManager<SensorGroupSettings>
    {
        public static SecuritySensorManager Current { get; private set; } = new();

        private readonly List<SensorGroup> sensorGroups = new();

        private int nextAutoGroupIndex = 0;

        internal int RecallSequence { get; private set; } = 0;

        internal static readonly SensorTriggerRequest SyncTriggerRequest = new();

        internal static readonly SensorSync SyncTrigger = new();

        protected override string DEFINITION_NAME => "SecuritySensor";

        public void BuildSensorGroup(SensorGroupSettings sensorGroupSettings)
        {
            if (sensorGroupSettings == null)
            {
                EOSLogger.Error("BuildSensorGroup: null sensorGroupSettings, skipped");
                return;
            }

            int groupIndex;
            if (sensorGroupSettings.Index == uint.MaxValue)
            {
                while (FindSensorGroup(nextAutoGroupIndex) != null)
                {
                    nextAutoGroupIndex++;
                }
                groupIndex = nextAutoGroupIndex++;
            }
            else
            {
                groupIndex = (int)sensorGroupSettings.Index;
                if (FindSensorGroup(groupIndex) != null)
                {
                    EOSLogger.Error($"BuildSensorGroup: duplicate SensorGroup index {groupIndex}, skipped");
                    return;
                }
            }

            var sg = SensorGroup.Instantiate(sensorGroupSettings, groupIndex);
            if (sg == null) return;

            sensorGroups.Add(sg);
            EOSLogger.Debug($"SensorGroup_{groupIndex} built");
        }

        private SensorGroup FindSensorGroup(int groupIndex) => sensorGroups.Find(sg => sg.SensorGroupIndex == groupIndex);

        internal static void RequestTrigger(int groupIndex, uint epoch)
        {
            var packet = new SensorTriggerPacket
            {
                groupIndex = groupIndex,
                epoch = epoch
            };

            if (SNet.IsMaster)
            {
                Current.HandleTriggerRequest(packet);
            }
            else
            {
                SyncTriggerRequest.Send(packet, SNet_ChannelType.GameOrderCritical);
            }
        }

        internal void HandleTriggerRequest(SensorTriggerPacket packet)
        {
            if (!SNet.IsMaster) return;

            var sg = FindSensorGroup(packet.groupIndex);
            if (sg == null)
            {
                EOSLogger.Error($"HandleTriggerRequest: invalid SensorGroup index {packet.groupIndex}");
                return;
            }

            if (!sg.IsLocallyEnabled || packet.epoch != sg.CurrentEpoch)
            {
                EOSLogger.Debug($"HandleTriggerRequest: SensorGroup_{packet.groupIndex} rejected stale trigger (enabled={sg.IsLocallyEnabled}, reqEpoch={packet.epoch}, curEpoch={sg.CurrentEpoch})");
                return;
            }

            SyncTrigger.Send(packet.groupIndex, null, SNet_ChannelType.GameOrderCritical);
        }

        internal void TriggerSensor(int groupIndex)
        {
            var sg = FindSensorGroup(groupIndex);
            if (sg == null)
            {
                EOSLogger.Error($"TriggerSensor: invalid SensorGroup index {groupIndex}");
                return;
            }

            sg.Settings?.EventsOnTrigger?
                .ForEach(e => WardenObjectiveManager.CheckAndExecuteEventsOnTrigger(e, e.Trigger, true));
            EOSLogger.Warning($"TriggerSensor: SensorGroup_{groupIndex} triggered");
        }

        private void BuildSecuritySensor()
        {
            var activeExpedition = RundownManager.ActiveExpedition;
            if (activeExpedition == null) return;
            if (!definitions.TryGetValue(activeExpedition.LevelLayoutData, out var levelDefs) || levelDefs?.Definitions == null) return;

            levelDefs.Definitions.ForEach(BuildSensorGroup);
        }

        private void Clear()
        {
            sensorGroups.ForEach(sg => sg.Destroy());
            sensorGroups.Clear();
            nextAutoGroupIndex = 0;
            RecallSequence = 0;
        }

        private void OnRecallDone()
        {
            int seq = ++RecallSequence;
            sensorGroups.ForEach(sg => sg.OnRecallDone(seq));
        }

        private void ToggleSensorGroup(WardenObjectiveEventData e)
        {
            int groupIndex = e.Count;
            var sg = FindSensorGroup(groupIndex);
            if (sg == null)
            {
                EOSLogger.Error($"ToggleSensorGroup: invalid SensorGroup index {groupIndex}");
                return;
            }

            sg.ChangeToState(e.Enabled ? ActiveState.ENABLED : ActiveState.DISABLED);
        }

        private void ToggleAllSensorGroups(WardenObjectiveEventData e)
        {
            ActiveState state = e.Enabled ? ActiveState.ENABLED : ActiveState.DISABLED;
            sensorGroups.ForEach(sg => sg.ChangeToState(state));
        }

        private SecuritySensorManager() : base()
        {
            LevelAPI.OnBuildStart += () => { Clear(); BuildSecuritySensor(); };
            LevelAPI.OnLevelCleanup += Clear;
            SNetEvents.OnRecallDone += OnRecallDone;

            EventAPI.OnExpeditionStarted += () => {
                sensorGroups.ForEach(sg => sg.StartMovingMovables());
            };

            EOSWardenEventManager.Current.AddEventDefinition(SensorEventType.ToggleSensorGroupState.ToString(), (int)SensorEventType.ToggleSensorGroupState, ToggleSensorGroup);
            EOSWardenEventManager.Current.AddEventDefinition(SensorEventType.ToggleAllSensorGroups.ToString(), (int)SensorEventType.ToggleAllSensorGroups, ToggleAllSensorGroups);
        }

        static SecuritySensorManager()
        {
            if (!SyncTriggerRequest.IsSetup) SyncTriggerRequest.Setup();
            if (!SyncTrigger.IsSetup) SyncTrigger.Setup();
        }
    }
}
