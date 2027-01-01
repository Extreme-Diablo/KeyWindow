namespace KeyWindow
{
    // Times are monotonic milliseconds. Only a positive frame can arm the grace period.
    internal sealed class HudPolicy
    {
        const int GraceMs=2000;
        bool field;
        long? deadline;

        internal bool Allows(long nowMs)
        {
            return field && (!deadline.HasValue || nowMs<deadline.Value);
        }

        internal bool GraceExpired(long nowMs)
        {
            return deadline.HasValue && nowMs>=deadline.Value;
        }

        internal bool Update(HudReading reading,long nowMs)
        {
            if(reading==HudReading.Uncertain && Allows(nowMs)){
                if(!deadline.HasValue)deadline=nowMs+GraceMs;
            }else{
                field=reading==HudReading.Field;
                deadline=null;
            }
            return field;
        }
    }
}
