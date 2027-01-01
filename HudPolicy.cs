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

        internal void Reset()
        {
            field=false;
            deadline=null;
        }

        internal bool Update(HudReading reading,long nowMs)
        {
            // A missing stripe and unclear skill colors share one deadline.
            // Neither can grant permission or refresh it without a new field frame.
            if((reading==HudReading.Uncertain || reading==HudReading.BarMissing) && Allows(nowMs)){
                if(!deadline.HasValue)deadline=nowMs+GraceMs;
            }else{
                field=reading==HudReading.Field;
                deadline=null;
            }
            return field;
        }
    }
}
