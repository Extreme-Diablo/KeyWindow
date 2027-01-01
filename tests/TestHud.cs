using System;

namespace KeyWindow
{
    // Private window tests have no game pixels. Supply their frame state explicitly.
    internal sealed class TestHud : IHudMonitor
    {
        internal string Block { get; set; }
        internal bool Center { get; set; }
        internal bool Closed { get; private set; }
        internal HudReading? Reading { get; set; }
        internal long Stamp { get; set; }
        public HudAction Action { get; set; }
        public string CurrentStatus { get { return Reading.HasValue ? HudSettings.OsdStatus(Reading.Value) : Block; } }

        public bool TryLatest(out HudReading reading,out long stamp)
        {
            reading=Reading.GetValueOrDefault();
            stamp=Stamp;
            return !Closed && Reading.HasValue;
        }

        public HudHistory.Frame[] Recent()
        {
            if(Closed || !Reading.HasValue)return null;
            return new[]{new HudHistory.Frame{Stamp=Stamp,Hud=Reading.Value,Reading=Reading.Value,Center=Center,Consecutive=1}};
        }

        public string BlockReason(out bool? center)
        {
            if(Closed)throw new ObjectDisposedException("TestHud");
            center=Center;
            return Block;
        }

        public void Dispose() { Closed=true; }
    }
}
