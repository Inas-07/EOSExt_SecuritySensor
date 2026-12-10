using ChainedPuzzles;
using EOSExt.SecuritySensor.Definition;
using ExtraObjectiveSetup.Utils;
using GTFO.API.Extensions;
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EOSExt.SecuritySensor
{
    public class MovableSensor
    {
        public GameObject movableGO { get; private set; }

        public CP_BasicMovable movingComp { get; private set; }

        private GameObject graphicsGO => movableGO != null && movableGO.transform.childCount > 0
            ? movableGO.transform.GetChild(0).gameObject
            : null;

        public static MovableSensor Instantiate(SensorSettings sensorSetting)
        {
            if (sensorSetting.MovingPosition == null || sensorSetting.MovingPosition.Count < 1)
            {
                EOSLogger.Error("SensorGroup.Instantiate: At least 1 moving position required to setup T-Sensor!");
                return null;
            }

            var startPosition = sensorSetting.Position.ToVector3();
            var scanPositions = new List<Vector3> { startPosition };

            foreach (var pos in sensorSetting.MovingPosition)
            {
                if (pos == null) continue;
                var vec = pos.ToVector3();
                if (!vec.Equals(scanPositions[^1]))
                {
                    scanPositions.Add(vec);
                }
            }

            if (scanPositions.Count < 2)
            {
                EOSLogger.Error("SensorGroup.Instantiate: At least 1 moving position distinct from Position is required to setup T-Sensor!");
                return null;
            }

            if (!startPosition.Equals(scanPositions[^1]))
            {
                scanPositions.Add(startPosition);
            }

            MovableSensor ms = new();
            try
            {
                ms.movableGO = Object.Instantiate(Assets.MovableSensor);
                ms.movingComp = ms.movableGO.GetComponent<CP_BasicMovable>();
                if (ms.movingComp == null)
                {
                    EOSLogger.Error("MovableSensor.Instantiate: MovableSensor prefab is missing CP_BasicMovable!");
                    ms.Destroy();
                    return null;
                }

                ms.movingComp.Setup();
                ms.movingComp.ScanPositions = scanPositions.ToIl2Cpp();
                ms.movingComp.m_amountOfPositions = scanPositions.Count - 1;
                if (sensorSetting.MovingSpeedMulti > 0)
                {
                    ms.movingComp.m_movementSpeed *= sensorSetting.MovingSpeedMulti;
                }

                return ms;
            }
            catch (Exception ex)
            {
                EOSLogger.Error($"MovableSensor.Instantiate: failed to initialize movable sensor:\n{ex}");
                ms.Destroy();
                return null;
            }
        }

        public void StartMoving() => StartMoving(true);

        public void StartMoving(bool enabled)
        {
            if (movingComp == null) return;

            movingComp.SyncUpdate();
            movingComp.StartMoving();

            if (enabled)
            {
                graphicsGO?.SetActive(true);
                movingComp.ResumeMovement();
            }
            else
            {
                movingComp.PauseMovement();
                graphicsGO?.SetActive(false);
            }
        }

        public void ResumeMoving()
        {
            graphicsGO?.SetActive(true);
            movingComp?.ResumeMovement();
        }

        public void StopMoving()
        {
            movingComp?.StopMoving();
            graphicsGO?.SetActive(false);
        }

        public void PauseMoving()
        {
            movingComp?.PauseMovement();
            graphicsGO?.SetActive(false);
        }

        public void SetGraphicsVisible(bool visible)
        {
            graphicsGO?.SetActive(visible);
        }

        public void Destroy()
        {
            if (movableGO != null)
            {
                Object.Destroy(movableGO);
            }
            movableGO = null;
            movingComp = null;
        }

        private MovableSensor()
        {

        }
    }
}
