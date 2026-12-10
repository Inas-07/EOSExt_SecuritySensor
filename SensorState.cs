namespace EOSExt.SecuritySensor
{
    public enum ActiveState
    {
        DISABLED,
        ENABLED,
    }

    public struct SensorGroupState
    {
        public ActiveState status;

        public uint epoch;

        public SensorGroupState() { }

        public SensorGroupState(SensorGroupState o)
        {
            status = o.status;
            epoch = o.epoch;
        }

        public SensorGroupState(ActiveState status, uint epoch = 0)
        {
            this.status = status;
            this.epoch = epoch;
        }
    }

    public struct SensorTriggerPacket
    {
        public int groupIndex;

        public uint epoch;
    }

    public struct MovableSensorLerp
    {
        public float lerp;

        public MovableSensorLerp() { }

        public MovableSensorLerp(MovableSensorLerp o) { lerp = o.lerp; }

        public MovableSensorLerp(float lerp) { this.lerp = lerp; }
    }
}
