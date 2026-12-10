using AmorLib.Networking;
using SNetwork;

namespace EOSExt.SecuritySensor
{
    /// <summary>
    /// Client-to-master trigger request carrying the sensor group's active epoch so the host can
    /// reject stale requests from an earlier enable window before broadcasting.
    /// </summary>
    internal sealed class SensorTriggerRequest : SyncedEventMasterOnly<SensorTriggerPacket>
    {
        public override string GUID => "EOS-SensorTriggerReq";

        protected override void Receive(SensorTriggerPacket packet)
        {
            if (!SNet.IsMaster) return;
            SecuritySensorManager.Current.HandleTriggerRequest(packet);
        }

        protected override void ReceiveLocal(SensorTriggerPacket packet)
        {
            // Clients wait for the host's accepted broadcast instead of firing locally.
        }
    }

    /// <summary>
    /// Broadcasts an accepted "sensor group triggered" event from master to every peer so the
    /// group events run on all clients.
    /// </summary>
    internal sealed class SensorSync : SyncedEvent<int>
    {
        public override string GUID => "EOS-SensorTriggerV2";

        protected override void Receive(int packet)
        {
            SecuritySensorManager.Current.TriggerSensor(packet);
        }

        protected override void ReceiveLocal(int packet)
        {
            Receive(packet);
        }
    }
}
