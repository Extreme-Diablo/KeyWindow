using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace KeyWindow
{
    // Only a transient delivery or availability failure can suspend a live run.
    // Never infer recovery eligibility from the translated error message.
    internal sealed class TransientInputException : InvalidOperationException
    {
        internal TransientInputException(string message):base(message){}
    }

    // Each delivery has its own budget. Delay the next timer tick that can
    // retry the operation, without blocking the UI thread between attempts.
    internal sealed class DeliveryRetry
    {
        static readonly int[] Delays={200,500,1000};
        long next;
        internal int Count { get; private set; }
        internal bool Ready(long now){return now>=next;}
        internal void Reset(){Count=0;next=0;}
        internal string Failed(string operation,int error,long now,long elapsed)
        {
            string detail=operation+" 실패 · "+elapsed+"ms · Win32 "+error+
                (error==1460 ? " (시간 초과)" : error==0 ? " (원인 미상)" : "");
            if(error!=0 && error!=1460)
                throw new InvalidOperationException(detail);
            if(Count==Delays.Length)
                throw new TransientInputException(detail+" · 재시도 "+Count+"회 소진");
            int delay=Delays[Count++];
            next=now+delay;
            return detail+" · 재시도 "+Count+"/"+Delays.Length+" · "+delay+"ms 후";
        }
    }

    // WM_*BUTTONUP follows its DOWN message. X1 and X2 share a message
    // number, with the changed button in the high word of wParam.
    internal sealed class MouseMessage
    {
        internal readonly Keys Key;
        internal readonly int Down,Flag,Identifier;
        MouseMessage(Keys key,int down,int flag,int id=0)
        {
            Key=key;Down=down;Flag=flag;Identifier=id<<16;
        }
        static readonly MouseMessage[] Buttons={
            new MouseMessage(Keys.LButton,0x201,0x01),
            new MouseMessage(Keys.RButton,0x204,0x02),
            new MouseMessage(Keys.MButton,0x207,0x10),
            new MouseMessage(Keys.XButton1,0x20b,0x20,1),
            new MouseMessage(Keys.XButton2,0x20b,0x40,2)
        };
        internal static MouseMessage ForKey(Keys key)
        {
            foreach(var button in Buttons)if(button.Key==key)return button;
            throw new InvalidOperationException("지원하지 않는 마우스 버튼입니다.");
        }
        internal static MouseMessage Decode(Message message)
        {
            if(message.Msg<0x201 || message.Msg>0x20c)return null;
            foreach(var button in Buttons)
                if((message.Msg==button.Down || message.Msg==button.Down+1) &&
                    (button.Identifier==0 || (message.WParam.ToInt64()&0xffff0000L)==button.Identifier))
                    return button;
            return null;
        }
    }

    internal sealed class Target
    {
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern int GetWindowText(IntPtr window, StringBuilder text, int n);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern bool IsHungAppWindow(IntPtr window);
        [DllImport("user32.dll")]
        static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);
        [DllImport("kernel32.dll")] static extern void SetLastError(uint error);
        [DllImport("user32.dll")]
        static extern IntPtr GetKeyboardLayout(uint threadId);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern uint MapVirtualKeyEx(uint key, uint mode, IntPtr layout);
        [DllImport("user32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        readonly IntPtr hwnd;
        internal IntPtr Window { get { return hwnd; } }
        internal bool StillOwned { get { return SameOwner(); } }
        readonly uint tid;
        readonly uint pid;
        readonly string caption;
        public readonly bool Demo;
        public bool IsGame { get; private set; }
        // Windows keeps a minimized window visible to the window manager.
        // Its input binding is still valid even when minimization was initiated outside the helper.
        internal bool Minimized { get { return IsGame && IsIconic(hwnd); } }
        public bool Hidden { get { return IsGame && !IsWindowVisible(hwnd); } }
        public uint Pid { get { return pid; } }
        public bool Foreground { get { return GetForegroundWindow() == hwnd; } }
        public bool Switching { get { return GetForegroundWindow()==IntPtr.Zero; } }
        public bool Hung { get { return !Demo && IsHungAppWindow(hwnd); } }
        public string Name { get { return Demo ? "테스트" : caption; } }

        static string Title(IntPtr h)
        {
            var b = new StringBuilder(512);
            GetWindowText(h, b, b.Capacity);
            return b.ToString();
        }

        Target(IntPtr h, uint id, bool test, string title)
        {
            if (h == IntPtr.Zero || h == new IntPtr(0xFFFF) || h == new IntPtr(-1))
                throw new InvalidOperationException("대상 창이 없습니다.");
            hwnd = h;
            pid = id;
            Demo = test;
            caption = title;
            uint owner;
            tid = GetWindowThreadProcessId(h, out owner);
            if (tid == 0 || owner != id || !Valid)
                throw new InvalidOperationException("대상 창이 바뀌었습니다. 다시 연결하세요.");
        }

        public static Target ForTest(IntPtr h)
        {
            using (var p = Process.GetCurrentProcess())
                return new Target(h, (uint)p.Id, true, null);
        }

        public static Target FindGame(string title)
        {
            var found=FindRunningGame(title);
            if (found==null) throw new InvalidOperationException("Diablo IV.exe에서 ‘" + title + "’ 창을 찾지 못했습니다.");
            return found;
        }

        internal static Target FindRunningGame(string title)
        {
            if (title != "디아블로 IV" && title != "Diablo IV")
                throw new InvalidOperationException("디아블로 IV 또는 Diablo IV 창만 지정할 수 있습니다.");
            var processes = Process.GetProcessesByName("Diablo IV");
            try
            {
                Target found = null;
                foreach (Process p in processes)
                {
                    IntPtr h = p.MainWindowHandle;
                    if (h == IntPtr.Zero || Title(h) != title) continue;
                    if (found != null) throw new InvalidOperationException("같은 이름의 게임 창이 여러 개입니다. 하나만 남겨 주세요.");
                    found = new Target(h, (uint)p.Id, false, title) { IsGame=true };
                }
                return found;
            }
            finally { foreach (Process p in processes) p.Dispose(); }
        }

        bool SameOwner()
        {
            uint owner;
            return GetWindowThreadProcessId(hwnd, out owner) == tid && owner == pid;
        }
        public bool Valid { get { return SameOwner() && (Demo || Title(hwnd) == caption); } }
        internal void CheckAvailable(bool checkVisibility=true)
        {
            if(!SameOwner())throw new InvalidOperationException("대상 창이 닫혔거나 소유자가 변경되었습니다.");
            string issue=Hung ? "대상 창이 응답하지 않습니다." : checkVisibility && Hidden ? "게임 창이 숨겨졌습니다." :
                !Demo && Title(hwnd)!=caption ? "대상 창 제목을 확인하지 못했습니다." : null;
            if(issue==null)return;
            if(IsGame && !Demo)throw new TransientInputException(issue);
            throw new InvalidOperationException(issue);
        }

        const uint WM_ACTIVATE = 0x0006;
        internal static bool TryNotify(IntPtr window,uint message,IntPtr w,IntPtr l,uint timeout,out int error)
        {
            IntPtr result;
            // SendMessageTimeout may fail without setting a last error on Windows.
            SetLastError(0);
            bool ok=SendMessageTimeout(window,message,w,l,0x23,timeout,out result)!=IntPtr.Zero;
            error=ok ? 0 : Marshal.GetLastWin32Error();
            return ok;
        }

        public bool BeginBackground(out int? failure)
        {
            failure=null;
            IntPtr other=GetForegroundWindow();
            if (other==IntPtr.Zero || other==hwnd) return false;
            if (!IsGame)throw new InvalidOperationException("활성 알림 대상이 게임 창이 아닙니다.");
            CheckAvailable();
            int error;
            // WA_ACTIVE is sent only to the selected game. Never change the system foreground window.
            if(!TryNotify(hwnd,WM_ACTIVATE,new IntPtr(1),other,500,out error)){
                if(error==0 || error==1460)CheckAvailable();
                failure=error;
                return false;
            }
            if (!Valid || Hidden || Hung){
                if(!EndBackground())throw new InvalidOperationException("창 상태 변경 중 비활성 알림 전달에 실패했습니다.");
                CheckAvailable();
                return false;
            }
            // A quick return to the game can race the synchronous notification.
            // Let the next tick re-evaluate focus without ending a valid run.
            IntPtr front=GetForegroundWindow();
            if(front==IntPtr.Zero || (front!=hwnd && !Minimized &&
                AimSession.DetectDisplay(this)!=GameDisplay.Windowed)){
                // The notification arrived, but the caller cannot record a
                // background session if the mode changed during WM_ACTIVATE.
                if(!EndBackground())throw new InvalidOperationException("창 전환 중 비활성 알림 전달에 실패했습니다.");
                return false;
            }
            return front!=hwnd;
        }

        public bool EndBackground()
        {
            // Keep WA_INACTIVE behind the last queued key-up, including the held key.
            IntPtr other=GetForegroundWindow();
            return !IsGame || other==hwnd || !SameOwner()
                || PostMessage(hwnd,WM_ACTIVATE,IntPtr.Zero,other);
        }

        readonly Dictionary<MouseMessage,Point> mouseDown=new Dictionary<MouseMessage,Point>();
        internal void ReleasePendingButtons()
        {
            if(mouseDown.Count==0)return;
            // A failed final UP can outlive a run when the same window is retained.
            foreach(var button in new List<MouseMessage>(mouseDown.Keys))
                PostButton(button,false,null);
        }
        bool PostButton(MouseMessage button,bool down,AimSession aim)
        {
            // Posting physical coordinates from a DPI-unaware thread scales them a second time.
            using(new AimSession.ButtonDpiScope(this)){
                Point point;
                if(down){
                    if(mouseDown.ContainsKey(button))return false;
                    var next=AimSession.ButtonPoint(this,aim);
                    if(!next.HasValue)return false;
                    point=next.Value;
                }else if(!mouseDown.TryGetValue(button,out point))return true;
                // Match UP to its original DOWN even if focus or the aim has changed.
                int state=button.Identifier | (down ? button.Flag : 0);
                foreach(var held in mouseDown.Keys)if(held!=button)state|=held.Flag;
                int position=(point.Y<<16) | (point.X&0xffff);
                Send((uint)(down ? button.Down : button.Down+1),state,position,down);
                if(down)mouseDown.Add(button,point);
                else mouseDown.Remove(button);
                return true;
            }
        }
        public bool Post(Keys key, bool down,AimSession aim=null)
        {
            if (!Profile.IsSupported(key)) throw new InvalidOperationException("지원하지 않는 키입니다. " + key);
            if (Profile.IsMouse(key))return PostButton(MouseMessage.ForKey(key),down,aim);
            uint code = MapVirtualKeyEx((uint)key, 4, GetKeyboardLayout(tid));
            // Some Korean layouts map right Ctrl/Alt to Hanja/Hangul. Preserve
            // their extended-key flags. A VK with no physical scan retains zero.
            if (code==0 && key==Keys.RControlKey) code=0xe01d;
            if (code==0 && key==Keys.RMenu) code=0xe038;
            int lp = 1 | (int)((code & 255) << 16);
            if ((code & 0xff00) == 0xe000) lp |= 1 << 24;
            if (!down) lp |= unchecked((int)0xc0000000);
            Send(down ? 0x0100u : 0x0101u,(int)key,lp,down);
            return true;
        }
        void Send(uint message,int value,int lp,bool down)
        {
            // A release may still be needed if the same window has just changed its title.
            if(down)CheckAvailable(false);
            else if(!SameOwner())throw new InvalidOperationException("대상 창 연결이 끊겼습니다.");
            if (!PostMessage(hwnd,message,new IntPtr(value),new IntPtr(lp)))
            {
                int e = Marshal.GetLastWin32Error();
                string detail=(message>=0x200 ? "마우스 버튼" : "키보드")+(down ? " 누름" : " 해제")+
                    " 전송 실패 · Win32 "+e+" · "+new Win32Exception(e).Message;
                // A full message queue rejected DOWN. A failed UP is never safe to retry as a new press.
                if(down && IsGame && e==1816)throw new TransientInputException(detail);
                throw new InvalidOperationException(detail);
            }
        }
    }

    internal sealed class Engine
    {
        sealed class Slot
        {
            public KeyRule Rule;
            public long Next, Up;
            public bool Down, Paused;
        }
        sealed class SequenceRun
        {
            public KeySequence Sequence;
            public int Index;
            public bool Down;
            public long Due;
            public long? SuspendedAt;
            public SequenceStep Step { get { return Sequence.Steps[Index]; } }
        }
        readonly List<Slot> slots = new List<Slot>();
        readonly List<SequenceRun> sequences = new List<SequenceRun>();
        readonly Target target;
        readonly Profile profile;
        Func<bool> hasGameFocus;
        readonly Func<IntPtr> readForeground;
        internal Func<AimSession> ReadAim { get; set; }
        IHudMonitor hud;
        internal IHudMonitor HudSource { get { return hud; } }
        // A settings change invalidates only the reader and its last decision.
        // SampleHud opens the replacement on the next eligible input tick.
        Func<IHudMonitor> openHud;
        internal Func<IHudMonitor> OpenHud {
            get { return openHud; }
            set { CloseHud();openHud=value; }
        }
        internal string HudBlock { get; private set; }
        // A HUD pause with automatic resume disabled belongs to regular rules.
        // It must survive a focus change without becoming a global tray pause.
        internal bool RegularResumeRequired { get; private set; }
        internal string RegularBlock { get { return SequenceOnly ? null :
            RegularResumeRequired ? "일반 동작 재개 대기" : HudBlock; } }
        internal void ResumeRegular()
        {
            RegularResumeRequired=false;
            CloseHud();
        }
        internal bool? CenterHud { get; private set; }
        internal string CurrentHudStatus { get { return hud==null ? null : hud.CurrentStatus; } }
        internal HudAction HudRequest { get; private set; }
        internal HudReading? LatestHud {
            get {
                HudReading reading;
                long stamp;
                return hud!=null && hud.TryLatest(out reading,out stamp) ? (HudReading?)reading : null;
            }
        }
        internal bool DeathConfirmed {
            get {
                if(hud==null || target.Minimized ||
                    (ForegroundOnly ? !hasGameFocus() : readForeground==null || readForeground()!=target.Window))return false;
                bool? center;
                hud.BlockReason(out center);
                return hud.Action==HudAction.Stop;
            }
        }
        internal string HudStatus { get { return RegularBlock ?? (CenterHud.HasValue ?
            (CenterHud.Value ? "가운데 HUD" : "왼쪽 HUD") : null); } }

        void CloseHud()
        {
            if(hud!=null)hud.Dispose();
            hud=null;
            HudBlock=null;
            HudRequest=HudAction.None;
            CenterHud=null;
        }

        void SampleHud(bool foreground)
        {
            if(OpenHud==null || Probing)return;
            if(!foreground || target.Minimized){
                // Background play is independent of capture. Discard both the last
                // reading and its grace period before the game regains focus.
                CloseHud();
                return;
            }
            if(hud==null)hud=OpenHud();
            bool? center;
            HudBlock=hud.BlockReason(out center);
            HudRequest=hud.Action;
            if(!SequenceOnly && HudRequest==HudAction.Pause)RegularResumeRequired=true;
            CenterHud=center;
        }
        internal bool UsesMouse {
            get { return slots.Exists(s=>Profile.IsMouse(s.Rule.Key)) ||
                sequences.Exists(s=>s.Sequence.Steps.Exists(step=>Profile.IsMouse(step.Key))); }
        }
        internal bool ForegroundOnly { get { return hasGameFocus!=null; } }
        internal AimSession.GameArea Area=new AimSession.GameArea(Size.Empty);
        internal Size GameSize { get { return Area.Start; } }
        internal void CheckGameSize()
        {
            Area.Verify(target,ReadAim==null ? null : ReadAim());
        }
        internal bool FocusPaused { get; private set; }
        readonly Random timerRandom;
        readonly DeliveryRetry activationRetry=new DeliveryRetry();
        readonly Action<string,bool> reportRetry;
        bool backgroundNotified;
        internal bool RestorePending { get; private set; }
        internal string RestoreReason { get; private set; }
        internal bool ForegroundPending { get; private set; }
        long recoverAt;
        internal bool RecoveryPending { get { return recoverAt!=0; } }
        internal bool WaitingForWindow { get { return RecoveryPending || ForegroundPending; } }
        internal string WaitStatus { get { return RecoveryPending ? "자동 복구 대기" : "활성 창 확인 대기"; } }
        bool? lastForeground;
        long? switchingSince;
        public bool Running { get; private set; }
        public bool Probing { get; private set; }
        public bool SequenceOnly { get; private set; }
        public int SequenceCount { get { return sequences.Count; } }
        public int Count { get; private set; }
        public int FourCount { get; private set; }
        public int FourBackgroundCount { get; private set; }
        public bool FourHeld { get { return slots.Exists(s=>s.Rule.Key==Keys.D4 && s.Rule.Hold && s.Down); } }
        readonly Dictionary<Keys,int> presses = new Dictionary<Keys,int>();
        public int PressCount(Keys key) { int n; return presses.TryGetValue(key,out n) ? n : 0; }

        public Engine(Target t,Profile p,Action<string,bool> reportRetry=null,Func<bool> hasGameFocus=null,
            Random timerRandom=null,Func<IntPtr> readForeground=null)
        {
            target=t;
            profile=p;
            this.timerRandom=timerRandom ?? new Random();
            this.hasGameFocus=hasGameFocus;
            this.reportRetry=reportRetry;
            this.readForeground=readForeground;
            if(t.IsGame && readForeground==null)this.readForeground=Target.GetForegroundWindow;
        }

        internal void ReportRetry(string detail,bool recovered=false)
        {
            if(reportRetry!=null)reportRetry(detail,recovered);
        }

        void Begin(bool probe, bool sequenceOnly)
        {
            if (Running) throw new InvalidOperationException("이미 실행 중입니다.");
            target.ReleasePendingButtons();
            if(!target.Minimized)Area=new AimSession.GameArea(Size.Empty){Log=Area.Log};
            CheckGameSize();
            slots.Clear();
            sequences.Clear();
            presses.Clear();
            Count = FourCount = FourBackgroundCount = 0;
            Probing = probe;
            SequenceOnly = sequenceOnly;
            Running = true;
        }

        public void Start(long nowMs, bool waitForAim=false)
        {
            // The user may have started a sequence before pressing the regular start key.
            if (Running && SequenceOnly)
            {
                // Ignore a manual-resume request that predates the regular run.
                if(HudRequest==HudAction.Pause)CloseHud();
                SequenceOnly=false;
            }
            else Begin(false, false);
            foreach (KeyRule r in profile.Rules)
                slots.Add(new Slot { Rule=r, Next=nowMs + r.Delay });
            Tick(nowMs, false, waitForAim);
        }

        public void Probe(Keys key, long nowMs)
        {
            Begin(true, false);
            slots.Add(new Slot { Rule=new KeyRule { Key=key }, Next=nowMs });
            Tick(nowMs, false);
        }

        public void StartSequence(KeySequence seq, long nowMs)
        {
            if (Probing || seq==null || seq.Type!=0) return;
            if (IsSequenceRunning(seq))
            {
                StopSequence(seq);
                return;
            }
            if (seq.Steps==null || seq.Steps.Count==0)
                throw new InvalidOperationException("연속 키에 동작을 하나 이상 지정하세요.");
            bool idle = !Running;
            if (idle) Begin(false, true);
            sequences.Add(new SequenceRun { Sequence=seq, Due=nowMs });
            // An active session's normal tick supplies its current pause and aim state.
            if (idle) Tick(nowMs, false);
        }

        SequenceRun FindRun(KeySequence seq)
        {
            if (seq==null) return null;
            // Toggle the row that fired, even when two rows have the same trigger.
            return sequences.Find(s=>s.Sequence==seq || (seq.Slot!=0 && s.Sequence.Slot==seq.Slot));
        }

        public bool IsSequenceRunning(KeySequence seq)
        {
            return FindRun(seq)!=null;
        }

        internal struct SequenceProgress
        {
            // Index points to the held key, or to the next key during a wait.
            public int Index;
            public bool Down, Paused;
            public long RemainingMs;
        }
        internal SequenceProgress? Progress(KeySequence seq,long nowMs)
        {
            var run=FindRun(seq);
            if(run==null)return null;
            return new SequenceProgress { Index=run.Index,Down=run.Down,Paused=run.SuspendedAt.HasValue,
                RemainingMs=Math.Max(0,run.Due-(run.SuspendedAt ?? nowMs)) };
        }

        public void StopSequence(KeySequence seq)
        {
            SequenceRun run=FindRun(seq);
            if (run==null) return;
            if (SequenceOnly && sequences.Count==1) { Stop(); return; }
            Release(run);
            sequences.Remove(run);
        }

        bool Press(Keys key)
        {
            bool fourInBackground = key==Keys.D4 && !target.Foreground;
            if(!target.Post(key,true,Profile.IsMouse(key) && ReadAim!=null ? ReadAim() : null))return false;
            Count++;
            presses[key]=PressCount(key)+1;
            if (key==Keys.D4) FourCount++;
            if (fourInBackground) FourBackgroundCount++;
            return true;
        }

        void Release(Slot s)
        {
            if (!s.Down) return;
            target.Post(s.Rule.Key, false);
            s.Down = false;
        }

        void Release(SequenceRun run)
        {
            if (!run.Down) return;
            target.Post(run.Step.Key, false);
            run.Down = false;
        }

        static bool SameKey(Keys first, Keys second)
        {
            return first==second || Profile.Family(first)==second || first==Profile.Family(second);
        }

        // Reserve only a running sequence's output keys, including its waits. Other rules
        // continue independently. Two sequences can share a key but never hold it twice.
        bool Reserved(Keys key)
        {
            foreach (SequenceRun run in sequences)
                foreach (SequenceStep step in run.Sequence.Steps)
                    if (SameKey(step.Key,key)) return true;
            return false;
        }

        void TickSequences(long nowMs, bool suspended)
        {
            for (int i=sequences.Count-1; i>=0; i--)
            {
                SequenceRun run=sequences[i];
                if (run.Down && (suspended || nowMs>=run.Due))
                {
                    Release(run);
                    // Start each wait at the actual key-up, even after a late UI tick.
                    run.Due=nowMs+run.Step.WaitMs;
                    run.Index=(run.Index+1)%run.Sequence.Steps.Count;
                }
                if (suspended)
                {
                    if (!run.SuspendedAt.HasValue) run.SuspendedAt=nowMs;
                    continue;
                }
                if (run.SuspendedAt.HasValue)
                {
                    run.Due+=nowMs-run.SuspendedAt.Value;
                    run.SuspendedAt=null;
                }
            }
            foreach (Slot slot in slots)
                if (slot.Down && Reserved(slot.Rule.Key)) Release(slot);
            if (suspended) return;
            foreach (SequenceRun run in sequences)
            {
                if (run.Down || nowMs<run.Due) continue;
                Keys key=run.Step.Key;
                // An earlier deadline gets the next turn even in a zero-wait loop.
                if (sequences.Exists(s=>(s.Down || s.Due<run.Due) && SameKey(s.Step.Key,key))) continue;
                if(!Press(key))continue;
                run.Down=true;
                run.Due=nowMs+timerRandom.Next(profile.MinPress,profile.MaxPress+1);
            }
        }

        internal void ChangeDisplay(bool direct,long now)
        {
            CloseHud();
            if(direct==ForegroundOnly)return;
            TickSequences(now,true);
            foreach(var slot in slots)Release(slot);
            if(backgroundNotified && !target.EndBackground())
                throw new InvalidOperationException("화면 모드 전환 중 비활성 알림 전달에 실패했습니다.");
            backgroundNotified=false;
            lastForeground=null;
            switchingSince=null;
            ForegroundPending=RestorePending=FocusPaused=false;
            activationRetry.Reset();
            hasGameFocus=null;
            if(direct)hasGameFocus=()=>target.Foreground && !target.Minimized && !target.Hidden;
        }
        internal void WindowRestored(string reason="최소화 해제")
        {
            // SW_SHOWNOACTIVATE can leave the foreground unchanged while the
            // game has cleared its activation and held keys. Keep lastForeground
            // so the next synchronization also releases any stale holds.
            if(Running && target.IsGame && !ForegroundOnly){
                RestoreReason=reason;
                RestorePending=true;
                activationRetry.Reset();
            }
        }
        internal bool SyncGameWindow(long nowMs, bool waitForAim=false)
        {
            if(ForegroundOnly)return hasGameFocus();
            if (readForeground==null) return true;
            if (Probing && !profile.Rules.Exists(r=>r.Key==slots[0].Rule.Key)) return true;
            // A single snapshot distinguishes a missing foreground from another app.
            // Keep short Alt+Tab transitions quiet. A longer gap invalidates the
            // activation cache, even if Windows returns to the same other app.
            IntPtr front=readForeground();
            if (front==IntPtr.Zero)
            {
                if (!switchingSince.HasValue) switchingSince=nowMs;
                long elapsed=nowMs-switchingSince.Value;
                if(!ForegroundPending && elapsed>=500){
                    ForegroundPending=true;
                    lastForeground=null;
                    activationRetry.Reset();
                    ReportRetry("전경 창 확인 대기 · "+elapsed+"ms · 입력 일시정지");
                }
                return false;
            }
            if(!ForegroundPending)switchingSince=null;
            bool foreground=front==target.Window;
            if(foreground)activationRetry.Reset();
            bool restoring=RestorePending && !target.Minimized;
            if (lastForeground==foreground && !restoring) return true;
            // Do not notify during the initial Alt+Tab transition. Waiting for the
            // cursor to reach the other app is independent of keyboard input.
            if (!foreground && (waitForAim || !activationRetry.Ready(nowMs)))return false;
            // A real focus transition may clear the game's held-key state. Re-arm only once.
            if (lastForeground.HasValue)
                foreach (Slot s in slots)
                    if (s.Down && s.Rule.Hold) { Release(s); s.Next=nowMs; }
            if(!foreground){
                int? failure;
                var timer=Stopwatch.StartNew();
                if(!target.BeginBackground(out failure)){
                    if(failure.HasValue)ReportRetry(activationRetry.Failed("활성 알림",failure.Value,
                        nowMs+timer.ElapsedMilliseconds,timer.ElapsedMilliseconds));
                    return false;
                }
                if(activationRetry.Count>0)ReportRetry("활성 알림 전달 성공 · 재시도 "+activationRetry.Count+"회",true);
                activationRetry.Reset();
            }
            backgroundNotified=!foreground;
            lastForeground=foreground;
            if(restoring)RestorePending=false;
            if(ForegroundPending){
                long elapsed=nowMs-switchingSince.Value;
                ForegroundPending=false;
                switchingSince=null;
                ReportRetry("전경 창 확인 및 입력 동기화 완료 · "+elapsed+"ms",true);
            }
            return true;
        }

        const int RecoveryInterval=2000;
        long recoveryStarted;
        int recoveryChecks;
        string recoveryBlock;
        internal Action<string> LogRecoveryWait { get; set; }
        void WaitingFor(string reason)
        {
            if(recoveryBlock==reason)return;
            recoveryBlock=reason;
            if(LogRecoveryWait!=null)LogRecoveryWait("자동 복구 보류 · "+reason+" · 확인 "+recoveryChecks+"회");
        }
        internal void WaitForRecovery(long now,TransientInputException error)
        {
            if(!Running || Probing || !target.IsGame || target.Demo || !target.StillOwned)
                throw new InvalidOperationException(error.Message,error);
            CloseHud();
            bool first=!RecoveryPending;
            if(first){
                recoveryStarted=now;
                recoveryChecks=0;
                recoveryBlock=null;
            }
            recoverAt=now+RecoveryInterval;
            lastForeground=null;
            ForegroundPending=false;
            switchingSince=null;
            activationRetry.Reset();
            TickSequences(now,true);
            foreach(var slot in slots){
                if(slot.Down && slot.Rule.Hold)slot.Next=now;
                Release(slot);
            }
            if(first)ReportRetry("자동 복구 대기 · "+error.Message+" · 같은 창 응답을 2초마다 확인");
            else WaitingFor(error.Message);
        }
        void Recover(long now,bool suspended)
        {
            if(!target.StillOwned)throw new InvalidOperationException("복구 중 대상 창이 닫혔거나 소유자가 변경되었습니다.");
            if(suspended || now<recoverAt)return;
            recoverAt=now+RecoveryInterval;
            recoveryChecks++;
            string reason=target.Hung ? "대상 창 응답 없음" : target.Hidden ? "대상 창 숨김" :
                !target.Valid ? "창 제목 불일치" : target.Switching ? "전경 창 미확인" :
                target.Minimized ? "실제 최소화" : ForegroundOnly && !hasGameFocus() ? "게임 복귀 대기" : null;
            if(reason!=null){WaitingFor(reason);return;}
            // Check the message loop without sending a test key or moving the cursor.
            int error;
            if(!Target.TryNotify(target.Window,0,IntPtr.Zero,IntPtr.Zero,150,out error)){
                if(error==0 || error==1460){WaitingFor("응답 확인 실패 · Win32 "+error);return;}
                throw new InvalidOperationException("자동 복구 응답 확인 실패 · Win32 "+error);
            }
            target.CheckAvailable();
            if(target.Minimized || target.Switching){WaitingFor("응답 확인 중 창 상태 변경");return;}
            var session=ReadAim==null ? null : ReadAim();
            if(session!=null && !ForegroundOnly)session.PrepareRecovery();
            CheckGameSize();
            if(!ForegroundOnly && AimSession.DetectDisplay(target)!=GameDisplay.Windowed)
                throw new InvalidOperationException("복구 중 게임 창 모드가 바뀌었습니다. 다시 시작하세요.");
            if(!SyncGameWindow(now)){WaitingFor("활성 상태 동기화 대기");return;}
            FocusPaused=false;
            recoverAt=0;
            ReportRetry("자동 복구 완료 · 같은 창 응답 및 입력 동기화 확인 · "+(now-recoveryStarted)+
                "ms 경과 · 확인 "+recoveryChecks+"회",true);
        }
        public void Tick(long nowMs, bool paused, bool waitForAim=false, bool suspendAll=false, bool protectReturn=false)
        {
            if (!Running) return;
            try
            {
                TickInput(nowMs,paused,waitForAim,suspendAll,protectReturn);
            }
            catch (Exception e)
            {
                try { Stop(); }
                catch (Exception release) { throw new InvalidOperationException(e.Message + " " + release.Message, e); }
                throw;
            }
        }
        void TickInput(long nowMs,bool paused,bool waitForAim,bool suspendAll,bool protectReturn)
        {
            try{
                if(RecoveryPending){
                    Recover(nowMs,suspendAll);
                    return;
                }
                // Direct play's focus predicate already pauses hidden and minimized windows.
                target.CheckAvailable(!ForegroundOnly);
                bool synced=!suspendAll && SyncGameWindow(nowMs,waitForAim);
                // Use the same foreground snapshot as input routing, including the
                // first tick of ordinary keys and standalone sequences.
                SampleHud(synced && (ForegroundOnly || lastForeground==true));
                if(!waitForAim)CheckGameSize();
                FocusPaused=!suspendAll && ForegroundOnly && !synced;
                // Sequences follow session-wide protections, independently of
                // regular pause keys, their release delay and HUD pause rules.
                bool blockAll=FocusPaused || suspendAll || protectReturn || HudRequest==HudAction.Stop;
                if (sequences.Count!=0)
                    TickSequences(nowMs,waitForAim || !synced || blockAll);
                // Focus loss suspends every rule, including rows exempt from the
                // manual pause key. Never send a background activation in this mode.
                if(blockAll || RegularBlock!=null){
                    foreach(Slot slot in slots){
                        Release(slot);
                        slot.Paused=true;
                    }
                    return;
                }
                if (waitForAim || ForegroundPending || activationRetry.Count>0)
                {
                    // Do not re-arm a held skill before the target point is ready.
                    foreach (Slot s in slots)
                    {
                        if (s.Down && s.Rule.Hold) s.Next=nowMs;
                        Release(s);
                    }
                    return;
                }
                if (!synced) return;
                foreach (Slot s in slots)
                {
                    KeyRule r = s.Rule;
                    if (paused && r.Pause)
                    {
                        Release(s);
                        s.Paused = true;
                        continue;
                    }
                    if (s.Paused) { s.Next = nowMs + r.Delay; s.Paused = false; }
                    if (s.Down && nowMs >= s.Up)
                    {
                        Release(s);
                        if (Probing) { Stop(); return; }
                        continue;
                    }
                    if (s.Down || nowMs < s.Next || Reserved(r.Key)) continue;
                    if(!Press(r.Key))continue;
                    s.Down = true;
                    if (r.Hold) { s.Up=long.MaxValue; continue; }
                    int duration = Probing ? 80 : r.PressMs>0 ? r.PressMs : timerRandom.Next(profile.MinPress, profile.MaxPress+1);
                    s.Up = nowMs + duration;
                    int randomMs=profile.RandomEnabled ? r.RandomMs : 0;
                    if (randomMs>0)
                    {
                        // INPUT varies the interval in both directions. Limit the range
                        // before sampling so short intervals do not pile up at 1 ms.
                        int lower=Math.Max(1,r.Interval-randomMs);
                        s.Next=nowMs+timerRandom.Next(lower,r.Interval+randomMs+1);
                    }
                    else if (!Probing && r.PressMs>0)
                    {
                        // Anchor fixed intervals to the deadline unless a tick was missed.
                        long due = s.Next + r.Interval;
                        s.Next = due > nowMs + duration + 20 ? due : nowMs + r.Interval;
                    }
                    else s.Next=nowMs+r.Interval;
                }
            }catch(TransientInputException e){WaitForRecovery(nowMs,e);}
        }

        public void Stop()
        {
            Running = false;
            RegularResumeRequired=false;
            CloseHud();
            FocusPaused=false;
            Probing = false;
            SequenceOnly = false;
            int failed=0;
            string firstFailure=null;
            foreach (SequenceRun run in sequences)
            {
                try { Release(run); }
                catch (InvalidOperationException e) { if(failed++==0)firstFailure=e.Message; }
            }
            sequences.Clear();
            foreach (Slot s in slots)
            {
                try { Release(s); }
                catch (InvalidOperationException e) { if(failed++==0)firstFailure=e.Message; }
            }
            lastForeground=null;
            RestorePending=false;
            ForegroundPending=false;
            recoverAt=0;
            activationRetry.Reset();
            switchingSince=null;
            bool restored=!backgroundNotified || target.EndBackground();
            backgroundNotified=false;
            if (failed>0 || !restored) throw new InvalidOperationException(
                (failed>0 ? "입력 해제 실패 "+failed+"건 · "+firstFailure+" " : "") +
                (!restored ? "비활성 알림을 전달하지 못했습니다. " : "") + "대상 창 상태를 확인하세요.");
        }
    }
}
