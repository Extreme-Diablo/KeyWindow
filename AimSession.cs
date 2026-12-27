using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace KeyWindow
{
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
                backgroundSince=null;
                Settling=false;
                Retry();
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
    internal sealed class AimSession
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
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr w,IntPtr l,uint flags,uint timeout,out IntPtr result);

        const uint PositionOnly=0x215; // NOSIZE | NOZORDER | NOACTIVATE | NOOWNERZORDER
        readonly Target target;
        readonly IntPtr game;
        readonly Point aim;
        readonly Size clientSize;
        readonly AimSchedule schedule=new AimSchedule();
        public int Updates { get; private set; }
        public string Status {
            get { return "시작 좌표 ("+aim.X+", "+aim.Y+")   ·   "+
                (target.Foreground ? "직접 조준" : moved ? "좌표 전달 중" : schedule.Settling ? "창 전환 중" :
                schedule.Pending ? "키 입력 중 · 조준 대기" : "좌표 전달 "+Updates+"회"); }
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
        static bool Normal(IntPtr w)
        {
            return (GetWindowLong(w,-16)&0xC00000)==0xC00000 && !IsZoomed(w) && (GetWindowLong(w,-20)&8)==0;
        }
        internal static AimSession Capture(Target t)
        {
            if(t==null || !t.IsGame || !t.Valid || !t.Foreground || t.Hidden)return null;
            var dpi=EnterPixels();
            try{
                if(!Normal(t.Window))return null;
                Size size=SizeOf(t.Window);
                Point cursor;
                if(!GetCursorPos(out cursor)||!t.Foreground)return null;
                return FromPoint(t,cursor-(Size)Origin(t.Window),size);
            }finally{SetThreadDpiAwarenessContext(dpi);}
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

        internal void Tick(long now,Engine engine)
        {
            var dpi=EnterPixels();
            try{
                IntPtr front=GetForegroundWindow();
                Point cursor=Point.Empty;
                bool hasCursor=front!=game && GetCursorPos(out cursor);
                bool overGame=hasCursor && GetAncestor(WindowFromPoint(cursor),2)==game;
                IntPtr eligible=hasCursor && !overGame && schedule.Pending && Behind(front,cursor) ? front : IntPtr.Zero;
                if(!schedule.CanTransfer(now,front==game,overGame,eligible)){
                    RestorePixels();
                    return;
                }
                if(now<nextStep)return;
                if(!target.Valid || target.Hidden || target.Hung || !Normal(game) || SizeOf(game)!=clientSize)
                    throw new InvalidOperationException("창 상태가 바뀌었습니다. 일반 창 모드에서 다시 시작하세요.");
                if(sent==4){
                    RestorePixels();
                    schedule.Delivered();
                    Updates++;
                    return;
                }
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
                IntPtr result;
                if(SendMessageTimeout(game,0x200,IntPtr.Zero,new IntPtr((aim.Y<<16)|(aim.X&65535)),0x23,150,out result)==IntPtr.Zero)
                    throw new InvalidOperationException("게임 창에 좌표를 전달하지 못했습니다.");
                sent++;
                nextStep=now+35;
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
            if(!target.StillOwned || target.Hidden || IsZoomed(game))
                throw new InvalidOperationException("창 상태가 변경되어 위치를 복구하지 못했습니다. 게임 창을 확인하세요.");
            Rect r;
            if(!SetWindowPos(game,IntPtr.Zero,initial.left,initial.top,0,0,PositionOnly)||
               !GetWindowRect(game,out r)||!r.Equals(initial)){
                if(!target.StillOwned || target.Hidden || IsZoomed(game) ||
                   !SetWindowPos(game,IntPtr.Zero,initial.left,initial.top,initial.right-initial.left,initial.bottom-initial.top,PositionOnly&~1u)||
                   !GetWindowRect(game,out r)||!r.Equals(initial))
                    throw new InvalidOperationException("창 위치 복구를 확인하지 못했습니다. 게임 창을 확인하세요.");
            }
            moved=false;
        }
    }
}
