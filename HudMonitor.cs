using System;
using System.Diagnostics;
using System.Threading;

namespace KeyWindow
{
    internal enum HudAction { None, Pause, Stop }

    // Owned by a single capture session. Copies contain only values, never pixels.
    internal sealed class HudHistory
    {
        internal struct Frame
        {
            internal long Stamp;
            internal HudReading Hud, Reading;
            internal bool? Center;
            internal int Consecutive;
            internal string Layout { get { return Center.HasValue ? (Center.Value ? "center" : "left") : null; } }
        }

        readonly Frame[] frames = new Frame[5];
        readonly int maxAge;
        int count;

        internal HudHistory(int maxAgeMs) { maxAge = maxAgeMs; }
        internal void Clear() { count = 0; }

        internal void Record(long stamp, HudReading hud, HudReading reading, bool? center, int? confirmed = null)
        {
            int run = 1;
            if (count != 0)
            {
                var last = frames[count - 1];
                if (stamp <= last.Stamp) return;
                if (stamp - last.Stamp >= maxAge) Clear();
                else if (last.Reading == reading && (!last.Center.HasValue || !center.HasValue || last.Center == center))
                    run = last.Consecutive + 1;
            }
            if (count == frames.Length)
            {
                count--;
                Array.Copy(frames, 1, frames, 0, count);
            }
            frames[count++] = new Frame { Stamp = stamp, Hud = hud, Reading = reading, Center = center,
                Consecutive = confirmed ?? run };
        }

        internal Frame[] Copy()
        {
            var copy = new Frame[count];
            Array.Copy(frames, copy, count);
            return copy;
        }
    }

    // A frame must be recent even when its classification would allow a longer grace.
    internal sealed class HudFeed
    {
        internal readonly int MaxAgeMs;
        readonly HudSettings settings;
        readonly HudHistory history;
        readonly HudPolicy policy=new HudPolicy();
        long? stamp;
        HudReading latest;
        int consecutive;
        bool passThrough;
        internal HudAction Action { get; private set; }
        internal bool? Center { get; private set; }
        string reason="게임 화면 확인 중";

        internal HudFeed(HudSettings settings)
        {
            this.settings=settings;
            MaxAgeMs=Math.Max(1000,settings.IntervalMs*3);
            history=new HudHistory(MaxAgeMs);
        }

        internal void Reset(string message)
        {
            history.Clear();
            ResetDecision(message);
        }

        void ResetDecision(string message)
        {
            policy.Reset();
            stamp=null;
            Center=null;
            consecutive=0;
            passThrough=false;
            Action=HudAction.None;
            reason=message;
        }

        internal void Publish(HudReading reading,long frameMs,bool center,HudReading? hud=null)
        {
            if(stamp.HasValue && frameMs<=stamp.Value)return;
            bool? side=reading==HudReading.Field || reading==HudReading.Town || reading==HudReading.Empty ||
                reading==HudReading.Mounted || reading==HudReading.Uncertain ? (bool?)center : null;
            if(stamp.HasValue && (frameMs-stamp.Value>=MaxAgeMs ||
                (side.HasValue && Center.HasValue && side!=Center)))ResetDecision("게임 화면 확인 중");
            CheckGrace(frameMs);
            consecutive=stamp.HasValue && latest==reading ? Math.Min(consecutive+1,settings.Confirmations) : 1;
            // Start the clock at the first missing stripe, before confirmation.
            // Retain the last known layout for invalidating grace on a HUD switch.
            bool missingInField=reading==HudReading.BarMissing && settings.PauseMissing && policy.Allows(frameMs);
            if(!missingInField)Center=side;
            stamp=frameMs;
            latest=reading;
            var raw=hud ?? reading;
            history.Record(frameMs,raw,reading,
                raw==HudReading.NoHud || raw==HudReading.BarMissing ? (bool?)null : center,consecutive);
            // A regular-only pause keeps the monitor live for sequences and
            // return protection. A confirmed death can still stop the session.
            if(Action==HudAction.Stop || (Action==HudAction.Pause &&
                !(reading==HudReading.Death && settings.StopOnDeath)))return;
            bool pause=settings.Pauses(reading);
            // Never delay a field reading. A transient negative may retain an existing
            // permission, but it cannot grant permission at startup or after a stale feed.
            if(pause && !missingInField && reading!=HudReading.Uncertain && consecutive<settings.Confirmations)return;
            passThrough=!pause && reading!=HudReading.Field;
            // An unchecked pause option bypasses the gate without arming a timer.
            if(passThrough)policy.Reset();
            bool allow=passThrough || policy.Update(reading,frameMs);
            reason=reading==HudReading.Town ? "마을 · 사냥 대기" :
                reading==HudReading.Uncertain || reading==HudReading.Field ? "사냥터 확인 대기" :
                HudSettings.Describe(reading);
            if(!allow && pause && reading!=HudReading.Uncertain){
                if(reading==HudReading.Death && settings.StopOnDeath)Action=HudAction.Stop;
                else if(!settings.AutoResume)Action=HudAction.Pause;
            }
        }

        internal bool TryLatest(long nowMs,out HudReading reading,out long frameMs)
        {
            reading=latest;
            frameMs=stamp.GetValueOrDefault();
            return stamp.HasValue && frameMs-nowMs<=50 && nowMs-frameMs<MaxAgeMs;
        }

        internal HudHistory.Frame[] Recent(long nowMs)
        {
            HudReading reading;
            long frameMs;
            return TryLatest(nowMs,out reading,out frameMs) ? history.Copy() : null;
        }

        void CheckGrace(long nowMs)
        {
            if(!settings.AutoResume && Action==HudAction.None && policy.GraceExpired(nowMs))
                Action=HudAction.Pause;
        }

        internal string BlockReason(long nowMs)
        {
            if(!stamp.HasValue)return reason;
            // DWM can timestamp the imminent presentation a few ms ahead of the poll.
            if(stamp.Value-nowMs>50 || nowMs-stamp.Value>=MaxAgeMs)return "새 게임 화면 대기";
            CheckGrace(nowMs);
            if(Action!=HudAction.None)return reason;
            return passThrough || policy.Allows(nowMs) ? null : reason;
        }
    }

    internal interface IHudMonitor : IDisposable
    {
        string BlockReason(out bool? center);
        string CurrentStatus { get; }
        HudAction Action { get; }
        bool TryLatest(out HudReading reading,out long stamp);
        HudHistory.Frame[] Recent();
    }

    // The MTA thread exclusively owns WGC and its mapped pixels. The input loop reads
    // only the decision, never waiting for graphics operations or native shutdown.
    internal sealed class HudMonitor : IHudMonitor
    {
        readonly HudFeed feed;
        readonly int interval;
        readonly IntPtr window;
        readonly uint pid;
        volatile bool stopped;

        internal HudMonitor(IntPtr window,uint pid,HudSettings settings)
        {
            this.window=window;
            this.pid=pid;
            interval=settings.IntervalMs;
            feed=new HudFeed(settings);
            var worker=new Thread(Run){IsBackground=true,Name="KeyWindow HUD"};
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        static long Now { get { return (long)(Stopwatch.GetTimestamp()*(1000.0/Stopwatch.Frequency)); } }

        public HudAction Action { get; private set; }

        public string CurrentStatus
        {
            get {
                lock(feed){
                    long now=Now,stamp;
                    HudReading reading;
                    return feed.TryLatest(now,out reading,out stamp) ? HudSettings.OsdStatus(reading) : feed.BlockReason(now);
                }
            }
        }

        public bool TryLatest(out HudReading reading,out long stamp)
        {
            lock(feed)return feed.TryLatest(Now,out reading,out stamp);
        }

        public HudHistory.Frame[] Recent()
        {
            lock(feed)return feed.Recent(Now);
        }

        public string BlockReason(out bool? detectedCenter)
        {
            lock(feed){
                long now=Now;
                HudReading reading;
                long stamp;
                string reason=feed.BlockReason(now);
                Action=feed.TryLatest(now,out reading,out stamp) ? feed.Action : HudAction.None;
                detectedCenter=feed.Center;
                return reason;
            }
        }

        bool Wait(int ms)
        {
            lock(feed){
                if(!stopped)Monitor.Wait(feed,ms);
                return !stopped;
            }
        }

        void Run()
        {
            HudDetector detector=null;
            HudScene scenes=null;
            while(!stopped){
                try{
                    if(detector==null)detector=new HudDetector();
                    if(scenes==null)scenes=new HudScene();
                    if(stopped)return;
                    using(var capture=new HudCapture(window,pid,interval)){
                        long last=Now-1;
                        while(!stopped){
                            IntPtr pixels;
                            int stride,width,height;
                            long stamp;
                            if(capture.TryRead(out pixels,out stride,out width,out height,out stamp) &&
                                stamp>last && Now-stamp<feed.MaxAgeMs){
                                bool detectedCenter;
                                HudReading hud=detector.Read(pixels,stride,width,height,out detectedCenter);
                                HudReading reading=scenes.Refine(hud,pixels,stride,width,height,detector.RecoveredBar);
                                lock(feed)feed.Publish(reading,stamp,detectedCenter,hud);
                                last=stamp;
                            }
                            if(Now-last>=2*feed.MaxAgeMs)break;
                            if(!Wait(interval))return;
                        }
                        lock(feed)feed.Reset("새 게임 화면 대기");
                    }
                }catch(Exception e){
                    lock(feed)feed.Reset("화면 캡처 재시도 · 0x"+e.HResult.ToString("X8"));
                    if(!Wait(2000))return;
                }
            }
        }

        public void Dispose()
        {
            lock(feed){
                stopped=true;
                Monitor.Pulse(feed);
            }
        }
    }
}
