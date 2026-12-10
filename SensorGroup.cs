using System;
using System.Collections.Generic;
using EOSExt.SecuritySensor.Component;
using EOSExt.SecuritySensor.Definition;
using ExtraObjectiveSetup;
using ExtraObjectiveSetup.Utils;
using AmorLib.Networking.StateReplicators;
using UnityEngine;
using SNetwork;
using TMPro;
using Object = UnityEngine.Object;

namespace EOSExt.SecuritySensor
{
    public class SensorGroup
    {
        private readonly List<GameObject> basicSensors = new();

        private readonly List<MovableSensor> movableSensors = new();

        private readonly List<SensorCollider> colliders = new();

        private ActiveState localState = ActiveState.ENABLED;

        private uint currentEpoch = 0;

        private uint highestEpoch = 0;

        private bool movablesStarted = false;

        public int SensorGroupIndex { get; private set; }

        public SensorGroupSettings Settings { get; private set; }

        public StateReplicator<SensorGroupState> StateReplicator { get; private set; }

        public IEnumerable<GameObject> BasicSensors => basicSensors;

        public IEnumerable<MovableSensor> MovableSensors => movableSensors;

        public ActiveState State => localState;

        internal bool IsLocallyEnabled => localState == ActiveState.ENABLED;

        internal uint CurrentEpoch => currentEpoch;

        public void ChangeToState(ActiveState status)
        {
            EOSLogger.Debug($"ChangeState: SecuritySensorGroup_{SensorGroupIndex} changed to state {status}");
            if (SNet.IsMaster)
            {
                if (StateReplicator != null && StateReplicator.IsValid)
                {
                    if (StateReplicator.State.status != status)
                    {
                        uint nextEpoch = status == ActiveState.ENABLED ? ++highestEpoch : currentEpoch;
                        StateReplicator.SetState(new SensorGroupState(status, nextEpoch));
                    }
                }
                else if (localState != status)
                {
                    uint nextEpoch = status == ActiveState.ENABLED ? ++highestEpoch : currentEpoch;
                    ApplyState(status, nextEpoch, isRecall: false, recallSequence: 0);
                }
            }
            else if (localState != status)
            {
                uint nextEpoch = status == ActiveState.ENABLED ? currentEpoch + 1u : currentEpoch;
                ApplyState(status, nextEpoch, isRecall: false, recallSequence: 0);
            }
        }

        private void OnStateChanged(SensorGroupState oldState, SensorGroupState newState, bool isRecall)
        {
            EOSLogger.Warning($"OnStateChanged: isRecall ? {isRecall}");

            if (newState.epoch > highestEpoch)
            {
                highestEpoch = newState.epoch;
            }

            if (isRecall)
            {
                EOSLogger.Debug($"Recalling: SecuritySensorGroup_{SensorGroupIndex} changed to state {newState.status}");
                if (SNet.IsMaster)
                {
                    // Allocate a fresh monotonic epoch that never rolls back to a pre-recall value,
                    // so pre-recall in-flight client requests cannot be accepted after recall.
                    uint freshEpoch = ++highestEpoch;
                    ApplyState(newState.status, freshEpoch, isRecall: true, SecuritySensorManager.Current.RecallSequence);
                    if (StateReplicator != null && StateReplicator.IsValid)
                    {
                        StateReplicator.SetState(new SensorGroupState(newState.status, freshEpoch));
                    }
                }
                else
                {
                    ApplyState(newState.status, newState.epoch, isRecall: true, SecuritySensorManager.Current.RecallSequence);
                }
            }
            else
            {
                currentEpoch = newState.epoch;
                if (localState != newState.status)
                {
                    ApplyState(newState.status, newState.epoch, isRecall: false, recallSequence: 0);
                }
            }
        }

        private void ApplyState(ActiveState status, uint epoch, bool isRecall, int recallSequence)
        {
            // Redundant non-recall same-state calls must not clear occupancy or force re-triggers.
            if (!isRecall && localState == status)
            {
                currentEpoch = epoch;
                return;
            }

            localState = status;
            currentEpoch = epoch;

            switch (status)
            {
                case ActiveState.ENABLED:
                    basicSensors.ForEach(sensorGO => { if (sensorGO != null) sensorGO.SetActive(true); });
                    if (movablesStarted)
                    {
                        ResumeMovingMovables();
                    }
                    else
                    {
                        movableSensors.ForEach(m => m.SetGraphicsVisible(true));
                    }
                    break;
                case ActiveState.DISABLED:
                    if (movablesStarted)
                    {
                        PauseMovingMovables();
                    }
                    else
                    {
                        movableSensors.ForEach(m => m.SetGraphicsVisible(false));
                    }
                    basicSensors.ForEach(sensorGO => { if (sensorGO != null) sensorGO.SetActive(false); });
                    break;
            }

            for (int i = 0; i < colliders.Count; i++)
            {
                var collider = colliders[i];
                if (collider != null)
                {
                    collider.OnGroupStateApplied(status, isRecall, recallSequence);
                }
            }
        }

        internal void OnRecallDone(int recallSequence)
        {
            bool groupEnabled = IsLocallyEnabled;
            for (int i = 0; i < colliders.Count; i++)
            {
                var collider = colliders[i];
                if (collider != null)
                {
                    collider.OnRecallDone(groupEnabled, recallSequence);
                }
            }
        }

        public static SensorGroup Instantiate(SensorGroupSettings sensorGroupSettings, int sensorGroupIndex)
        {
            if (sensorGroupSettings == null)
            {
                EOSLogger.Error($"SensorGroup.Instantiate: null settings for SensorGroup_{sensorGroupIndex}");
                return null;
            }

            SensorGroup sg = new SensorGroup();
            sg.SensorGroupIndex = sensorGroupIndex;
            sg.Settings = sensorGroupSettings;

            try
            {
                uint allotedID = EOSNetworking.AllotReplicatorID();
                if (allotedID == EOSNetworking.INVALID_ID)
                {
                    EOSLogger.Error($"SensorGroup.Instantiate: replicator ID depleted, aborting SensorGroup_{sensorGroupIndex}...");
                    sg.Destroy();
                    return null;
                }

                sg.StateReplicator = StateReplicator<SensorGroupState>.Create(allotedID, new SensorGroupState(ActiveState.ENABLED, 0u), LifeTimeType.Session);
                if (sg.StateReplicator == null)
                {
                    EOSLogger.Error($"SensorGroup.Instantiate: failed to create StateReplicator with ID {allotedID}, aborting SensorGroup_{sensorGroupIndex}...");
                    sg.Destroy();
                    return null;
                }
                sg.StateReplicator.OnStateChanged += sg.OnStateChanged;

                if (sensorGroupSettings.SensorGroup != null)
                {
                    foreach (var sensorSetting in sensorGroupSettings.SensorGroup)
                    {
                        if (sensorSetting == null || sensorSetting.Position == null)
                        {
                            EOSLogger.Error($"SensorGroup.Instantiate: null sensor setting in SensorGroup_{sensorGroupIndex}, skipped");
                            continue;
                        }

                        var position = sensorSetting.Position.ToVector3();
                        if (position == Vector3.zeroVector) continue;

                        GameObject sensorGO = null;
                        switch (sensorSetting.SensorType)
                        {
                            case SensorType.BASIC:
                                sensorGO = Object.Instantiate(Assets.CircleSensor);
                                sg.basicSensors.Add(sensorGO);
                                break;
                            case SensorType.MOVABLE:
                                var movableSensor = MovableSensor.Instantiate(sensorSetting);
                                if (movableSensor == null)
                                {
                                    EOSLogger.Error("ERROR: failed to build movable sensor");
                                    continue;
                                }
                                sensorGO = movableSensor.movableGO;
                                sg.movableSensors.Add(movableSensor);
                                break;
                            default:
                                EOSLogger.Error($"Unsupported SensorType {sensorSetting.SensorType}, skipped");
                                continue;
                        }

                        sensorGO.transform.SetPositionAndRotation(position, Quaternion.identityQuaternion);

                        float height = 0.6f / 3.7f;
                        sensorGO.transform.localScale = new Vector3(sensorSetting.Radius, sensorSetting.Radius, sensorSetting.Radius);
                        sensorGO.transform.localPosition += Vector3.up * height;

                        var sensorCollider = sensorGO.AddComponent<SensorCollider>();
                        sensorCollider.Setup(sensorSetting, sg);
                        sg.colliders.Add(sensorCollider);

                        sensorGO.transform.GetChild(0).GetChild(1)
                            .gameObject.GetComponentInChildren<Renderer>()
                            .material.SetColor("_ColorA", (sensorSetting.Color ?? new EOSColor()).ToUnityColor());

                        var infoGO = sensorGO.transform.GetChild(0).GetChild(2);
                        var corruptedTMPProGO = infoGO.GetChild(0).gameObject;
                        corruptedTMPProGO.transform.SetParent(null);
                        GameObject.Destroy(corruptedTMPProGO);

                        var TMPProGO = VanillaTMPPros.Instantiate(infoGO.gameObject);

                        var text = TMPProGO.GetComponent<TextMeshPro>();
                        if (text != null)
                        {
                            text.SetText(sensorSetting.Text);
                            text.m_fontColor = text.m_fontColor32 = (sensorSetting.TextColor ?? new EOSColor()).ToUnityColor();
                        }
                        else
                        {
                            EOSLogger.Error("NO TEXT!");
                        }
                        sensorGO.SetActive(true);
                    }
                }

                return sg;
            }
            catch (Exception ex)
            {
                EOSLogger.Error($"SensorGroup.Instantiate: failed to build SensorGroup_{sensorGroupIndex}:\n{ex}");
                sg.Destroy();
                return null;
            }
        }

        public void StartMovingMovables()
        {
            movablesStarted = true;
            bool enabled = IsLocallyEnabled;
            movableSensors.ForEach(movable => movable.StartMoving(enabled));
        }

        public void PauseMovingMovables() => movableSensors.ForEach(movable => movable.PauseMoving());

        public void ResumeMovingMovables() => movableSensors.ForEach(movable => movable.ResumeMoving());

        public void Destroy()
        {
            basicSensors.ForEach(go => { if (go != null) Object.Destroy(go); });
            basicSensors.Clear();
            movableSensors.ForEach(m => m.Destroy());
            movableSensors.Clear();
            colliders.Clear();
            if (StateReplicator != null)
            {
                StateReplicator.OnStateChanged -= OnStateChanged;
                StateReplicator.Unload();
                StateReplicator = null;
            }
            Settings = null;
        }

        private SensorGroup() { }
    }
}
