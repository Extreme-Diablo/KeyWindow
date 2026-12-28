using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace KeyWindow
{
    internal enum GameDisplay { Windowed, FullScreen, Maximized }

    // The initial focus change and a safe opportunity to position the window
    // have different deadlines. Mouse activity must never restart the first one.
    internal sealed class AimSchedule
    {
        const int SettleMs=160;
        long? backgroundSince;
        IntPtr candidate;
        long readyAt;
        internal bool Settling { get; private set; }
        internal bool Pending { get; private set; }
        internal AimSchedule() { Pending=true; }

        internal bool PauseKeys(bool moving) { return Settling || moving; }
        internal void Reset()
        {
            backgroundSince=null;
            Settling=false;
            Retry();
        }
        internal void Retry()
        {
            candidate=IntPtr.Zero;
            Pending=true;
        }
        internal void Delivered()
        {
            candidate=IntPtr.Zero;
            Pending=false;
        }
        internal bool CanTransfer(long now,bool gameActive,bool overGame,IntPtr eligibleWindow)
        {
            if(gameActive){
                Reset();
                return false;
            }
            if(!backgroundSince.HasValue)backgroundSince=now;
            Settling=now-backgroundSince.Value<SettleMs;
            if(overGame)Retry();
            if(!Pending || overGame || eligibleWindow==IntPtr.Zero){
                candidate=IntPtr.Zero;
                return false;
            }
            if(candidate!=eligibleWindow){
                candidate=eligibleWindow;
                readyAt=now+SettleMs;
            }
            return now>=readyAt;
        }
    }

    // Per-run state. Only the bound game window is ever positioned or notified.
    internal sealed partial class AimSession
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int left,top,right,bottom; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref Point p);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Rect r);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Rect r);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flag);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint cmd);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
        internal static bool TrySendPoint(IntPtr window,Point point,out int error)
        {
            return Target.TryNotify(window,0x200,IntPtr.Zero,new IntPtr((point.Y<<16)|(point.X&65535)),150,out error);
        }

        const uint PositionOnly=0x215; // NOSIZE | NOZORDER | NOACTIVATE | NOOWNERZORDER
        readonly Target target;
        readonly IntPtr game;
        readonly Point aim;
        readonly Size clientSize;
        readonly AimSchedule schedule=new AimSchedule();
        readonly DeliveryRetry pointRetry=new DeliveryRetry();
        public int Updates { get; private set; }
        public string Status {
            get { return "시작 좌표 ("+aim.X+", "+aim.Y+") · 좌표 전달 "+Updates+"회"; }
        }
        AimSession(Target t,Point anchor,Size size) { target=t;game=t.Window;aim=anchor;clientSize=size; }

        static IntPtr EnterPixels()
        {
            var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
            if(previous==IntPtr.Zero)throw new InvalidOperationException("화면 배율을 확인하지 못했습니다.");
            return previous;
        }
        static Size SizeOf(IntPtr w)
        {
            Rect r;
            if(!GetClientRect(w,out r))throw new InvalidOperationException("게임 화면 크기를 확인하지 못했습니다.");
            return new Size(r.right-r.left,r.bottom-r.top);
        }
        static Point Origin(IntPtr w)
        {
            var p=Point.Empty;
            if(!ClientToScreen(w,ref p))throw new InvalidOperationException("게임 화면 위치를 확인하지 못했습니다.");
            return p;
        }
        // Only read the desktop cursor for direct play. Background clicks use
        // the saved client point even when the window has been moved off screen.
        internal static Point? ButtonPoint(Target t,AimSession saved)
        {
            // The in-process WinForms receiver uses the helper's logical units.
            if(t.Demo){
                var size=SizeOf(t.Window);
                return new Point(size.Width/2,size.Height/2);
            }
            if(!t.Foreground && saved==null)return null;
            var dpi=EnterPixels();
            try{
                if(!t.Foreground){
                    if(saved==null || saved.target!=t || t.Switching)return null;
                    if(!t.Minimized && SizeOf(t.Window)!=saved.clientSize)return null;
                    return saved.aim;
                }
                return CursorPoint(t);
            }finally{SetThreadDpiAwarenessContext(dpi);}
        }
        static Point? CursorPoint(Target t)
        {
            Point cursor;
            if(t.Minimized || !GetCursorPos(out cursor) || GetAncestor(WindowFromPoint(cursor),2)!=t.Window)return null;
            Point point=cursor-(Size)Origin(t.Window);
            if(!new Rectangle(Point.Empty,SizeOf(t.Window)).Contains(point) || !t.Foreground)return null;
            return point;
        }
        internal static bool CursorInTarget(Target t)
        {
            var dpi=EnterPixels();
            try{return CursorPoint(t).HasValue;}
            finally{SetThreadDpiAwarenessContext(dpi);}
        }
        const int Caption=0x00C00000;
        internal static GameDisplay DetectDisplay(Target t)
        {
            if(t==null || !t.IsGame || t.Demo || t.Minimized)return GameDisplay.Windowed;
            IntPtr w=t.Window;
            if(IsZoomed(w))return GameDisplay.Maximized;
            // Borderless games can cover the monitor without setting WS_MAXIMIZE.
            if((GetWindowLong(w,-16)&Caption)!=Caption)return GameDisplay.FullScreen;
            var dpi=EnterPixels();
            try{
                var client=new Rectangle(Origin(w),SizeOf(w));
                return client.Contains(System.Windows.Forms.Screen.FromHandle(w).Bounds)
                    ? GameDisplay.FullScreen : GameDisplay.Windowed;
            }finally{SetThreadDpiAwarenessContext(dpi);}
        }
        static bool Normal(IntPtr w)
        {
            return (GetWindowLong(w,-16)&Caption)==Caption && !IsZoomed(w) && (GetWindowLong(w,-20)&8)==0;
        }
        internal static AimSession Capture(Target t)
        {
            if(t==null || !t.IsGame || !t.Valid || !t.Foreground || t.Hidden || t.Minimized)return null;
            var dpi=EnterPixels();
            try{
                if(!Normal(t.Window))return null;
                Size size=SizeOf(t.Window);
                Point cursor;
                if(!GetCursorPos(out cursor))return null;
                Point point=cursor-(Size)Origin(t.Window);
                return t.Foreground && !t.Minimized ? FromPoint(t,point,size) : null;
            }finally{SetThreadDpiAwarenessContext(dpi);}
        }
        internal static bool Recapture(Target t,ref AimSession current,Func<Target,AimSession> capture)
        {
            // Never discard the saved window position while a transfer is in flight.
            if(current!=null && (current.moved || current.target!=t))return false;
            if(DetectDisplay(t)!=GameDisplay.Windowed)return false;
            var next=capture(t);
            if(next==null || next.target!=t)return false;
            // A new anchor starts a fresh delivery schedule, not a new input run.
            if(current!=null)next.Updates=current.Updates;
            current=next;
            return true;
        }
        internal static AimSession FromPoint(Target t,Point point,Size size)
        {
            if(t==null || !t.IsGame || !new Rectangle(Point.Empty,size).Contains(point))return null;
            return new AimSession(t,point,size);
        }
        static bool Above(IntPtr app,IntPtr gameWindow)
        {
            for(int i=0;i<256 && app!=IntPtr.Zero;i++,app=GetWindow(app,2))
                if(app==gameWindow)return true;
            return false;
        }
        static bool MouseDown()
        {
            return GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0 || GetAsyncKeyState(4)<0 ||
                GetAsyncKeyState(5)<0 || GetAsyncKeyState(6)<0;
        }
        bool Behind(IntPtr front,Point cursor)
        {
            return front!=IntPtr.Zero && front!=game && GetForegroundWindow()==front &&
                GetAncestor(WindowFromPoint(cursor),2)==front && Above(front,game) && !MouseDown();
        }
        Rect initial;
        Point offset;
        bool moved;
        int sent;
        long nextStep;
        internal bool Waiting { get { return schedule.PauseKeys(moved); } }
        internal bool Delivered { get { return !schedule.Pending && !moved; } }
        internal void ResetAfterMinimize()
        {
            // The original point and the delivery counter belong to the F1 run.
            // Only the timing and completion state of the last transfer are stale.
            schedule.Reset();
            pointRetry.Reset();
        }

        // This move outlives a single coordinate transfer. In particular it must never
        // keep the engine in Waiting or replace the transient transfer's initial rect.
        internal sealed partial class Parking
        {
            [StructLayout(LayoutKind.Sequential)]
            struct Placement {
                internal int length,flags,show;
                internal Point min,max;
                internal Rect normal;
            }
            [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
            [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref Rect rect,uint flags);
            [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
            [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd,ref Placement p);
            [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd,ref Placement p);
            [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);
            Target owner;
            bool native,windowsPlacement;
            Rect home;
            Placement original;
            internal bool Parked { get { return owner!=null; } }
            internal bool Native { get { return Parked && native; } }
            internal bool RestoredExternally {
                get { return Parked && !owner.Minimized && (native || MonitorFromWindow(owner.Window,0)!=IntPtr.Zero); }
            }
            internal string Method { get { return native ? "실제 최소화" : "화면 밖 이동"; } }

            const int ExStyle=-20, NoActivate=0x08000000; // GWL_EXSTYLE, WS_EX_NOACTIVATE
            const uint OrderOnly=0x213; // NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER
            Target excluded;

            // Windows picks the next active window even if it is entirely off screen.
            // Exclude only this parked game for the duration of helper minimization.
            internal bool BeginHelperMinimize()
            {
                if(excluded!=null || !Parked || native || !owner.StillOwned || owner.Minimized ||
                    owner.Foreground || owner.Hidden || owner.Hung || RestoredExternally)return false;
                var t=owner;
                int style=GetWindowLong(t.Window,ExStyle);
                if((style&NoActivate)!=0)return false;
                int before=SetWindowLong(t.Window,ExStyle,style|NoActivate);
                if((before&NoActivate)!=0)return false;
                if((GetWindowLong(t.Window,ExStyle)&NoActivate)==0){
                    // If the game rejects the style, at least prefer other open windows.
                    if(t.StillOwned && !t.Foreground && Normal(t.Window))
                        SetWindowPos(t.Window,new IntPtr(1),0,0,0,0,OrderOnly); // HWND_BOTTOM
                    return false;
                }
                excluded=t;
                return true;
            }
            internal bool EndHelperMinimize()
            {
                var t=excluded;
                if(t==null)return true;
                if(t.StillOwned){
                    // Preserve any other style changes made by the game in the meantime.
                    int style=GetWindowLong(t.Window,ExStyle);
                    if((style&NoActivate)!=0){
                        SetWindowLong(t.Window,ExStyle,style&~NoActivate);
                        if((GetWindowLong(t.Window,ExStyle)&NoActivate)!=0)return false;
                    }
                }
                excluded=null;
                return true;
            }

            internal static bool Reveal(Target target,IntPtr helper)
            {
                // A native restore without activation can leave the game at the bottom
                // of the Z order. A manual restore must also uncover it, keeping the
                // active helper accessible and leaving the keyboard focus untouched.
                if(target==null || !target.IsGame || target.Demo || !target.StillOwned ||
                    target.Minimized || target.Hidden || target.Hung)return false;
                if(target.Foreground)return true;
                var after=GetForegroundWindow()==helper ? helper : IntPtr.Zero; // HWND_TOP
                return SetWindowPos(target.Window,after,0,0,0,0,OrderOnly);
            }

            // A title-bar or taskbar minimize is already complete. Do not show the
            // window or use its iconic (-32000,-32000) bounds as the restore point.
            internal bool ObserveMinimize(Target target)
            {
                if((Parked && native) || !target.Minimized || !target.StillOwned || target.Hidden)return false;
                windowsPlacement=!Parked;
                owner=target;
                native=true;
                return true;
            }

            internal void Minimize(Target target,bool native)
            {
                if(Parked || target==null || !target.IsGame || target.Demo || target.Foreground || target.Switching)return;
                var dpi=EnterPixels();
                try {
                    var window=target.Window;
                    original=new Placement{length=Marshal.SizeOf(typeof(Placement))};
                    if(!target.Valid || target.Hidden || target.Minimized || target.Hung || !Normal(window) ||
                        !GetWindowRect(window,out home) || !GetWindowPlacement(window,ref original) ||
                        MonitorFromRect(ref home,0)==IntPtr.Zero)
                        throw new InvalidOperationException("화면에 보이는 일반 창 모드에서 최소화를 사용하세요.");
                    Size size=SizeOf(window);
                    // SM_YVIRTUALSCREEN + SM_CYVIRTUALSCREEN includes monitors above and below the primary.
                    int y=GetSystemMetrics(77)+GetSystemMetrics(79)+64;
                    if(target.Foreground || target.Switching || !target.StillOwned)return;
                    if(!native){
                        SaveRecovery(target,y);
                        if(target.Foreground || target.Switching || !target.Valid || target.Minimized || target.Hidden){
                            ReleaseOwner();
                            return;
                        }
                    }
                    owner=target;
                    this.native=native;
                    windowsPlacement=false;
                    if(native){
                        ShowWindow(window,7); // SW_SHOWMINNOACTIVE
                        if(!owner.Minimized)throw new InvalidOperationException("게임 창을 최소화하지 못했습니다.");
                        return;
                    }
                    Rect actual;
                    if(!SetWindowPos(window,IntPtr.Zero,home.left,y,0,0,PositionOnly) ||
                        !GetWindowRect(window,out actual) || MonitorFromRect(ref actual,0)!=IntPtr.Zero ||
                        target.Hidden || SizeOf(window)!=size)
                        throw new InvalidOperationException("게임 창을 화면 밖으로 옮기지 못했습니다.");
                    if(target.Foreground)Restore();
                } catch {
                    Restore();
                    throw;
                } finally { SetThreadDpiAwarenessContext(dpi); }
            }

            static Rect VisibleHome(Rect saved)
            {
                if(MonitorFromRect(ref saved,0)!=IntPtr.Zero)return saved;
                // The monitor holding the original position was disconnected.
                int w=saved.right-saved.left,h=saved.bottom-saved.top;
                saved.left=Math.Max(0,(GetSystemMetrics(0)-w)/2);
                saved.top=Math.Max(0,(GetSystemMetrics(1)-h)/2);
                saved.right=saved.left+w;saved.bottom=saved.top+h;
                return saved;
            }

            internal void Restore()
            {
                EndHelperMinimize();
                if(!Parked)return;
                if(!owner.StillOwned){ReleaseOwner();return;}
                var dpi=EnterPixels();
                try {
                    var window=owner.Window;
                    if(native){
                        if(owner.Minimized)ShowWindow(window,4); // SW_SHOWNOACTIVATE
                        if(owner.Minimized)throw new InvalidOperationException("게임 창을 복구하지 못했습니다. 복구를 다시 누르세요.");
                        if(windowsPlacement){ReleaseOwner();return;}
                    }
                    bool restored;
                    if(owner.Minimized || IsZoomed(window)){
                        // Preserve a real minimize/maximize while repairing the normal position.
                        var p=new Placement{length=original.length};
                        restored=GetWindowPlacement(window,ref p);
                        p.normal=original.normal;
                        if(owner.Minimized)p.show=7; // SW_SHOWMINNOACTIVE
                        restored=restored && SetWindowPlacement(window,ref p);
                    }else{
                        Rect actual;
                        int w=home.right-home.left,h=home.bottom-home.top;
                        home=VisibleHome(home);
                        restored=SetWindowPos(window,IntPtr.Zero,home.left,home.top,0,0,PositionOnly) &&
                            GetWindowRect(window,out actual) && actual.Equals(home);
                        if(!restored && owner.StillOwned && !owner.Hidden && !IsZoomed(window))
                            restored=SetWindowPos(window,IntPtr.Zero,home.left,home.top,w,h,PositionOnly&~1u) &&
                                GetWindowRect(window,out actual) && actual.Equals(home);
                    }
                    if(!restored)throw new InvalidOperationException("게임 창을 원위치로 돌리지 못했습니다. 복구를 다시 누르세요.");
                    ReleaseOwner();
                } finally { SetThreadDpiAwarenessContext(dpi); }
            }
        }

        void PointFailed(long now,long elapsed,int error,Engine engine)
        {
            int step=sent+1;
            schedule.Retry();
            if(target.Minimized)return; // Restore the temporary offset when the window returns.
            var restoring=Stopwatch.StartNew();
            RestorePixels();
            if(!target.Valid || target.Hidden || target.Hung || !Normal(game) || SizeOf(game)!=clientSize)
                throw new InvalidOperationException("좌표 전달 실패 · 게임 창 상태 변경 · Win32 "+error);
            // Discard partial transfers. A retry must sample a fresh cursor position
            // and pass the foreground and ownership checks again from the start.
            engine.ReportRetry(pointRetry.Failed("조준 좌표 "+step+"/4",error,
                now+restoring.ElapsedMilliseconds,elapsed));
        }

        internal void Tick(long now,Engine engine)
        {
            if(target.Minimized)return;
            var dpi=EnterPixels();
            try{
                IntPtr front=GetForegroundWindow();
                if(front==game)pointRetry.Reset();
                Point cursor=Point.Empty;
                bool hasCursor=front!=game && GetCursorPos(out cursor);
                bool overGame=hasCursor && GetAncestor(WindowFromPoint(cursor),2)==game;
                IntPtr eligible=hasCursor && !overGame && schedule.Pending && Behind(front,cursor) ? front : IntPtr.Zero;
                if(!schedule.CanTransfer(now,front==game,overGame,eligible)){
                    RestorePixels();
                    return;
                }
                if(now<nextStep || !pointRetry.Ready(now) || target.Minimized)return;
                if(!target.Valid || target.Hidden || target.Hung || !Normal(game) || SizeOf(game)!=clientSize)
                    throw new InvalidOperationException("창 상태가 바뀌었습니다. 일반 창 모드에서 다시 시작하세요.");
                if(sent==4){
                    RestorePixels();
                    schedule.Delivered();
                    Updates++;
                    if(pointRetry.Count>0)engine.ReportRetry("조준 좌표 전달 성공 · 재시도 "+pointRetry.Count+"회",true);
                    pointRetry.Reset();
                    return;
                }
                var attempt=Stopwatch.StartNew();
                if(!moved){
                    if(!engine.SyncGameWindow(now))return;
                    if(!GetWindowRect(game,out initial))throw new InvalidOperationException("게임 창 위치를 저장하지 못했습니다.");
                    offset=Origin(game);
                    offset.Offset(-initial.left,-initial.top);
                }
                // One step per timer event so F2 and window close can interrupt at any point.
                if(!GetCursorPos(out cursor) || !Behind(front,cursor)){
                    schedule.Retry();
                    RestorePixels();
                    return;
                }
                int x=cursor.X-aim.X-offset.X,y=cursor.Y-aim.Y-offset.Y;
                if(!SetWindowPos(game,IntPtr.Zero,x,y,0,0,PositionOnly))
                    throw new InvalidOperationException("게임 창 위치를 조정하지 못했습니다.");
                moved=true;
                if(!target.Valid || target.Hidden || SizeOf(game)!=clientSize || Origin(game)!=cursor-(Size)aim)
                    throw new InvalidOperationException("게임 창 위치 또는 크기가 바뀌었습니다.");
                // Recheck after SetWindowPos. Switching apps mid-transfer is
                // recoverable. Do not send stale coordinates or end the run.
                if(!GetCursorPos(out cursor) || !Behind(front,cursor)){
                    schedule.Retry();
                    RestorePixels();
                    return;
                }
                int error;
                long started=attempt.ElapsedMilliseconds;
                if(!TrySendPoint(game,aim,out error)){
                    long elapsed=attempt.ElapsedMilliseconds;
                    PointFailed(now+elapsed,elapsed-started,error,engine);
                    return;
                }
                sent++;
                nextStep=now+35;
            }catch(InvalidOperationException){
                // The user can minimize mid-transfer. Wait for a normal window
                // before restoring its transient position, and never fake delivery.
                if(!target.Minimized || target.Hidden || !target.Valid || target.Hung)throw;
                schedule.Retry();
            }finally{SetThreadDpiAwarenessContext(dpi);}
        }
        internal void Restore()
        {
            if(!moved)return;
            var dpi=EnterPixels();
            try { RestorePixels(); }
            finally { SetThreadDpiAwarenessContext(dpi); }
        }
        void RestorePixels()
        {
            sent=0;
            nextStep=0;
            if(!moved)return;
            if(!target.StillOwned || target.Hidden || target.Minimized || IsZoomed(game))
                throw new InvalidOperationException("창 상태가 변경되어 위치를 복구하지 못했습니다. 게임 창을 확인하세요.");
            Rect r;
            if(!SetWindowPos(game,IntPtr.Zero,initial.left,initial.top,0,0,PositionOnly)||
               !GetWindowRect(game,out r)||!r.Equals(initial)){
                if(!target.StillOwned || target.Hidden || target.Minimized || IsZoomed(game) ||
                   !SetWindowPos(game,IntPtr.Zero,initial.left,initial.top,initial.right-initial.left,initial.bottom-initial.top,PositionOnly&~1u)||
                   !GetWindowRect(game,out r)||!r.Equals(initial))
                    throw new InvalidOperationException("창 위치 복구를 확인하지 못했습니다. 게임 창을 확인하세요.");
            }
            moved=false;
        }
    }
}
