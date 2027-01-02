using System;
using System.Collections.Generic;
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

    // A window can be clamped to a monitor even though SetWindowPos succeeds.
    // Keep this separate from delivery timeouts: a restored, responsive window
    // can still accept keys while the cursor is over an unreachable location.
    internal sealed class AimPositionRetry
    {
        static readonly int[] Delays={200,500,1000};
        long next;
        IntPtr blockedWindow;
        Point blockedCursor;
        internal int Count { get; private set; }
        internal bool Deferred { get { return Count>Delays.Length; } }
        internal void Reset(){Count=0;next=0;}
        internal int Failed(long now,IntPtr front,Point cursor)
        {
            if(Count<Delays.Length){
                int delay=Delays[Count++];
                next=now+delay;
                return delay;
            }
            Count=Delays.Length+1;
            blockedWindow=front;
            blockedCursor=cursor;
            next=now+1000;
            return 0;
        }
        internal bool Ready(long now,IntPtr front,Point cursor)
        {
            if(now<next)return false;
            if(!Deferred)return true;
            if(front==blockedWindow && Math.Abs(cursor.X-blockedCursor.X)<32 &&
                Math.Abs(cursor.Y-blockedCursor.Y)<32)return false;
            Reset();
            return true;
        }
    }

    // Per-run state. Only the bound game window is ever positioned or notified.
    internal sealed partial class AimSession
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int left,top,right,bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { public int size; public Rect bounds,work; public uint flags; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref Point p);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Rect r);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Rect r);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
        [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr GetMenu(IntPtr window);
        [DllImport("user32.dll")] static extern bool AdjustWindowRectExForDpi(ref Rect rect,int style,bool menu,int extended,uint dpi);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point,uint flags);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref Rect rect,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,uint flag);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint cmd);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
        internal static bool TrySendPoint(IntPtr window,Point point,out int error)
        {
            return Target.TryNotify(window,0x200,IntPtr.Zero,new IntPtr((point.Y<<16)|(point.X&65535)),300,out error);
        }

        const uint PositionOnly=0x215; // NOSIZE | NOZORDER | NOACTIVATE | NOOWNERZORDER
        readonly Target target;
        readonly IntPtr game;
        readonly Point aim;
        GameArea area;
        Size clientSize { get { return area.Current; } }
        readonly AimSchedule schedule=new AimSchedule();
        readonly DeliveryRetry pointRetry=new DeliveryRetry();
        readonly AimPositionRetry positionRetry=new AimPositionRetry();
        internal string PositionStatus {
            get { return positionRetry.Deferred ? "조준 보류" : positionRetry.Count>0 ? "조준 재시도" : ""; }
        }
        public int Updates { get; private set; }
        public string Status {
            get { return "시작 좌표 ("+aim.X+", "+aim.Y+") · 좌표 전달 "+Updates+"회"+
                (PositionStatus=="" ? "" : " · "+PositionStatus); }
        }
        AimSession(Target t,Point anchor,Size size) { target=t;game=t.Window;aim=anchor;area=new GameArea(size); }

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
        // Keep one baseline for the entire run. Only the measured dimensions follow
        // small display changes, including after a new F1 point or a recovery.
        internal sealed class GameArea
        {
            const int Tolerance=5;
            internal Size Start { get; private set; }
            internal Size Current { get; private set; }
            internal Action<string,string> Log { get; set; }
            internal GameArea(Size start){Start=Current=start;}
            internal bool Fits(Size size)
            {
                return size.Width>0 && size.Height>0 && (Start.IsEmpty ||
                    (Math.Abs(size.Width-Start.Width)<=Tolerance && Math.Abs(size.Height-Start.Height)<=Tolerance));
            }
            internal void Observe(Size current,Point? anchor=null,string phase=null)
            {
                if(current.Width<=0 || current.Height<=0)
                    throw new InvalidOperationException("게임 영역 크기를 확인할 수 없습니다. 게임에서 다시 시작하세요.");
                if(!Fits(current))throw SizeChanged(Start,current,phase);
                if(anchor.HasValue && !new Rectangle(Point.Empty,current).Contains(anchor.Value))
                    throw new InvalidOperationException("게임 영역 크기 변경 · 시작 "+Dimensions(Start)+" · 현재 "+
                        Dimensions(current)+" · 조준점 "+XY(anchor.Value)+"이 영역을 벗어났습니다. 게임에서 다시 시작하세요.");
                if(Start.IsEmpty)Start=current;
                if(Current==current)return;
                var previous=Current;
                Current=current;
                if(Log!=null && !previous.IsEmpty)
                    Log("게임 영역 크기 허용","시작 "+Dimensions(Start)+" · 이전 "+Dimensions(previous)+
                        " · 현재 "+Dimensions(current)+" · 허용 범위 ±"+Tolerance+"픽셀");
            }
            internal void Verify(Target t,AimSession session=null)
            {
                // Iconic windows have no usable client rectangle until restored.
                if(!t.IsGame || t.Demo || t.Minimized || t.Hidden || !t.StillOwned || t.Hung)return;
                var dpi=EnterPixels();
                try{
                    var current=SizeOf(t.Window);
                    if(t.Minimized)return;
                    Observe(current,session==null ? (Point?)null : session.aim);
                    if(session!=null)session.area=this;
                }finally{SetThreadDpiAwarenessContext(dpi);}
            }
        }
        static InvalidOperationException SizeChanged(Size saved,Size current,string phase=null)
        {
            return new InvalidOperationException((phase==null ? "" : phase+" ")+"게임 영역 크기 변경 · 시작 "+Dimensions(saved)+
                " · 현재 "+Dimensions(current)+" · 게임에서 다시 시작하세요.");
        }
        static Point Origin(IntPtr w)
        {
            var p=Point.Empty;
            if(!ClientToScreen(w,ref p))throw new InvalidOperationException("게임 화면 위치를 확인하지 못했습니다.");
            return p;
        }
        // Keep physical client pixels through PostMessage, including a later UP.
        // The private WinForms receiver instead uses the helper's logical units.
        internal struct ButtonDpiScope : IDisposable
        {
            readonly IntPtr previous;
            internal ButtonDpiScope(Target target)
            {
                previous=target.Demo ? IntPtr.Zero : EnterPixels();
            }
            public void Dispose()
            {
                if(previous!=IntPtr.Zero)SetThreadDpiAwarenessContext(previous);
            }
        }
        // Called inside ButtonDpiScope. Background clicks use the saved client
        // point even when the window has been moved off screen.
        internal static Point? ButtonPoint(Target t,AimSession saved)
        {
            if(t.Demo){
                var size=SizeOf(t.Window);
                return new Point(size.Width/2,size.Height/2);
            }
            if(t.Foreground)return CursorPoint(t);
            if(saved==null || saved.target!=t || t.Switching)return null;
            if(!t.Minimized){
                var current=SizeOf(t.Window);
                if(!t.Minimized)saved.area.Observe(current,saved.aim);
            }
            return saved.aim;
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
                return client.Contains(AsRectangle(MonitorData(MonitorFromWindow(w,2)).bounds))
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
            if(current!=null){
                next.Updates=current.Updates;
                if(next.clientSize==current.clientSize)next.frames=current.frames;
                current.area.Observe(next.clientSize,next.aim);
                next.area=current.area;
            }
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
        string TransferBlock(IntPtr front,Point cursor)
        {
            if(front==IntPtr.Zero)return "전경 창 미확인";
            if(front==game || GetForegroundWindow()!=front)return "전경 창 변경";
            if(GetAncestor(WindowFromPoint(cursor),2)!=front)return "커서가 활성 창을 벗어남";
            if(!Above(front,game))return "창 순서 변경";
            return MouseDown() ? "마우스 버튼 누름" : null;
        }
        Rect initial;
        Rectangle initialClient,initialWork;
        Size lastPlacedSize,frameSize;
        Point offset;
        FrameOffsets frames=new FrameOffsets();
        Point expectedOrigin;
        uint initialDpi;
        IntPtr initialMonitor;
        uint moveDpi;
        IntPtr moveMonitor;
        bool CrossedDisplay { get { return moveMonitor!=MonitorFromWindow(game,2) || moveDpi!=GetDpiForWindow(game); } }
        internal Action<string,string> Log { get; set; }
        static string XY(Point p){return "("+p.X+", "+p.Y+")";}
        static string Dimensions(Size size){return size.Width+"×"+size.Height;}
        static string Bounds(Rect r)
        {
            return XY(new Point(r.left,r.top))+" "+Dimensions(new Size(r.right-r.left,r.bottom-r.top));
        }
        // Diagnostic reads must not mask the operation's original Win32 error.
        string CurrentGeometry(string frame="실제 창")
        {
            if(!target.StillOwned)return "대상 변경 · 실제 창 확인 불가";
            Rect r;
            var p=Point.Empty;
            string window=GetWindowRect(game,out r) ? Bounds(r) : "확인 불가";
            string origin=ClientToScreen(game,ref p) ? XY(p) : "위치 미확인";
            string size=GetClientRect(game,out r) ? Dimensions(new Size(r.right-r.left,r.bottom-r.top)) : "크기 미확인";
            return frame+" "+window+" · 실제 영역 "+origin+" "+size+" · 창 DPI "+GetDpiForWindow(game)+
                " · 현재 화면 "+DisplayInfo(MonitorFromWindow(game,2));
        }
        static string DisplayInfo(IntPtr monitor)
        {
            var info=new MonitorInfo{size=Marshal.SizeOf(typeof(MonitorInfo))};
            if(monitor==IntPtr.Zero || !GetMonitorInfo(monitor,ref info))return "화면 정보 없음";
            // Read effective DPI in the same per-monitor context as the position.
            uint x,y;
            string scale=GetDpiForMonitor(monitor,0,out x,out y)==0 && x>0
                ? ((x*100+48)/96)+"% ("+x+" DPI)" : "배율 미확인";
            return ((info.flags&1)!=0 ? "주 " : "보조 ")+Bounds(info.bounds)+" "+scale;
        }
        static MonitorInfo MonitorData(IntPtr monitor)
        {
            var info=new MonitorInfo{size=Marshal.SizeOf(typeof(MonitorInfo))};
            if(monitor==IntPtr.Zero || !GetMonitorInfo(monitor,ref info))
                throw new InvalidOperationException("모니터 작업 영역을 확인하지 못했습니다.");
            return info;
        }
        static Rectangle AsRectangle(Rect r)
        {
            return Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom);
        }
        static Rectangle HomeWork(Rect frame)
        {
            return AsRectangle(MonitorData(MonitorFromRect(ref frame,1)).work); // default to primary
        }
        internal static Rectangle FitHome(Rectangle savedClient,Rectangle work,int captionHeight)
        {
            int x=Math.Max(work.Left,Math.Min(savedClient.Left,work.Right-savedClient.Width));
            int y=Math.Max(work.Top+captionHeight,Math.Min(savedClient.Top,work.Bottom-savedClient.Height));
            return new Rectangle(x,y,savedClient.Width,savedClient.Height);
        }
        // After a DPI transition the old outer bounds may no longer describe
        // the same client. Measure the current frame before making one correction.
        static bool AlignClient(IntPtr window,Rectangle desired,Rect actual,Rectangle client)
        {
            var frame=AsRectangle(actual);
            var outer=frame.Size+desired.Size-client.Size;
            if(outer.Width<=0 || outer.Height<=0)return false;
            uint flags=desired.Size==client.Size ? PositionOnly : PositionOnly&~1u;
            return SetWindowPos(window,IntPtr.Zero,frame.Left+desired.Left-client.Left,
                frame.Top+desired.Top-client.Top,outer.Width,outer.Height,flags);
        }
        static bool RestoreClient(IntPtr window,Func<bool> owned,Rect frame,Rectangle saved,
            Rectangle savedWork,Action<string,string> log,GameArea area=null)
        {
            var work=HomeWork(frame);
            bool relocate=work!=savedWork || MonitorFromRect(ref frame,0)==IntPtr.Zero;
            var desired=relocate ? FitHome(saved,work,Math.Max(0,saved.Top-frame.top)) : saved;
            int x=frame.left+desired.Left-saved.Left,y=frame.top+desired.Top-saved.Top;
            Rect actual;
            var beforeDpi=GetDpiForWindow(window);
            var beforeMonitor=MonitorFromWindow(window,2);
            var beforeSize=SizeOf(window);
            if(!owned() || !SetWindowPos(window,IntPtr.Zero,x,y,0,0,PositionOnly) ||
                !owned() || !GetWindowRect(window,out actual))return false;
            var client=new Rectangle(Origin(window),SizeOf(window));
            // Compare with the run baseline, even when the two measurements
            // are at opposite ends of the tolerance range. Position stays exact.
            if(area!=null && area.Fits(client.Size)){
                saved.Size=client.Size;
                desired.Size=client.Size;
            }
            if(client.Size!=desired.Size && beforeSize==desired.Size &&
                beforeDpi==GetDpiForWindow(window) && beforeMonitor==MonitorFromWindow(window,2))
                throw SizeChanged(desired.Size,client.Size);
            int caption=Math.Max(0,client.Top-actual.top);
            if(relocate || (saved.Top-frame.top<caption && frame.top>=work.Top && desired.Top-caption<work.Top))
                desired=FitHome(saved,work,caption);
            bool adjust=client!=desired;
            if(adjust){
                if(!owned() || !AlignClient(window,desired,actual,client) || !owned() ||
                    !GetWindowRect(window,out actual))return false;
                client=new Rectangle(Origin(window),SizeOf(window));
                if(area!=null && area.Fits(client.Size))desired.Size=client.Size;
            }
            bool ok=client==desired && MonitorFromRect(ref actual,0)!=IntPtr.Zero;
            if(log!=null && (adjust || relocate || !ok || !actual.Equals(frame)))
                log("창 복원 보정",(relocate ? "화면 배치 변경 · " : "")+(ok ? "일치" : "불일치")+
                    " · 목표 영역 "+XY(desired.Location)+" "+Dimensions(desired.Size)+
                    " · 실제 영역 "+XY(client.Location)+" "+Dimensions(client.Size)+" · 실제 창 "+Bounds(actual));
            return ok;
        }
        internal static Point DesiredOrigin(Point cursor,Point aim){return cursor-(Size)aim;}

        // A frame belongs to one game, monitor layout, DPI and window style.
        // Coordinates inside the game are always physical pixels, never scaled.
        internal struct FrameContext
        {
            internal IntPtr Monitor;
            internal Rectangle Bounds;
            internal uint Dpi;
            internal int Style,Extended;
            internal bool Menu;

            internal bool Insets(uint dpi,out Point inset)
            {
                var rect=new Rect();
                inset=Point.Empty;
                if(dpi==0 || !AdjustWindowRectExForDpi(ref rect,Style,Menu,Extended,dpi))return false;
                inset=new Point(-rect.left,-rect.top);
                return true;
            }
        }
        internal sealed class FrameOffsets
        {
            struct Sample {internal FrameContext Context; internal Point Offset;}
            readonly Dictionary<IntPtr,Sample> measured=new Dictionary<IntPtr,Sample>();
            internal void Remember(FrameContext context,Point actual)
            {
                measured[context.Monitor]=new Sample{Context=context,Offset=actual};
            }
            internal Point Predict(Point current,uint fromDpi,FrameContext destination,out string method)
            {
                Sample sample;
                if(measured.TryGetValue(destination.Monitor,out sample) && sample.Context.Equals(destination)){
                    method="실측 재사용";
                    return sample.Offset;
                }
                // Apply the change in the standard frame to the observed frame.
                // This preserves game-specific padding and Windows' DPI rounding.
                Point from,to;
                if(fromDpi!=destination.Dpi && destination.Insets(fromDpi,out from) && destination.Insets(destination.Dpi,out to)){
                    method="DPI 예측";
                    return new Point(current.X+to.X-from.X,current.Y+to.Y-from.Y);
                }
                method="현재 창";
                return current;
            }
        }
        bool TryFrame(IntPtr monitor,out FrameContext frame)
        {
            frame=new FrameContext();
            if(monitor==IntPtr.Zero || GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(game))!=2)
                return false;
            var info=new MonitorInfo{size=Marshal.SizeOf(typeof(MonitorInfo))};
            uint x,y;
            if(!GetMonitorInfo(monitor,ref info) || GetDpiForMonitor(monitor,0,out x,out y)!=0 || x==0)return false;
            frame=new FrameContext{Monitor=monitor,Bounds=AsRectangle(info.bounds),Dpi=x,
                Style=GetWindowLong(game,-16),Extended=GetWindowLong(game,-20),Menu=GetMenu(game)!=IntPtr.Zero};
            return true;
        }
        IntPtr Destination(Point inset)
        {
            Point p=expectedOrigin-(Size)inset;
            var rect=new Rect{left=p.X,top=p.Y,right=p.X+frameSize.Width,bottom=p.Y+frameSize.Height};
            return MonitorFromRect(ref rect,2);
        }
        Point PredictOffset(out string method)
        {
            method="현재 창";
            // The cursor can be on a different screen from most of the window.
            IntPtr destination=Destination(offset);
            FrameContext frame;
            if(destination==moveMonitor || moveMonitor==IntPtr.Zero || moveDpi==0 ||
                !TryFrame(destination,out frame))return offset;
            Point predicted=frames.Predict(offset,moveDpi,frame,out method);
            if(predicted==offset || Destination(predicted)==destination)return predicted;
            method="화면 경계";
            return offset;
        }
        bool moved;
        internal bool Moving { get { return moved; } }
        int sent;
        // The temporary move ends before backoff. Keep acknowledged messages
        // separate from sent, which RestorePixels clears even during settling.
        int resumeSent;
        IntPtr resumeFront;
        long nextStep;
        internal bool Waiting { get { return schedule.PauseKeys(moved); } }
        internal bool Delivered { get { return !schedule.Pending && !moved; } }
        internal void ResetAfterMinimize()
        {
            resumeSent=0;
            ResetDelivery();
        }
        void ResetDelivery()
        {
            // The original point and the delivery counter belong to the F1 run.
            // Only the timing and completion state of the last transfer are stale.
            schedule.Reset();
            pointRetry.Reset();
            positionRetry.Reset();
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
            delegate bool MonitorVisitor(IntPtr monitor,IntPtr dc,ref Rect bounds,IntPtr data);
            [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,MonitorVisitor visitor,IntPtr data);
            static int ParkedTop()
            {
                int bottom=int.MinValue;
                MonitorVisitor visit=delegate(IntPtr monitor,IntPtr dc,ref Rect bounds,IntPtr data){
                    bottom=Math.Max(bottom,bounds.bottom);
                    return true;
                };
                if(!EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,visit,IntPtr.Zero) || bottom==int.MinValue)
                    throw new InvalidOperationException("화면 밖 이동 위치를 확인하지 못했습니다.");
                return bottom+64;
            }
            [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd,ref Placement p);
            [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd,ref Placement p);
            [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);
            Target owner;
            bool native,windowsPlacement;
            Rect home;
            Rectangle homeClient,homeWork;
            internal Size SavedSize { get { return Parked && !windowsPlacement ? homeClient.Size : Size.Empty; } }
            Placement original;
            internal bool Parked { get { return owner!=null; } }
            internal bool Native { get { return Parked && native; } }
            internal bool WorkAreaChanged {
                get {
                    if(!Parked || native)return false;
                    var dpi=EnterPixels();
                    try{return HomeWork(home)!=homeWork;}
                    finally{SetThreadDpiAwarenessContext(dpi);}
                }
            }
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

            internal void Minimize(Target target,bool native,GameArea area=null)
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
                    homeClient=new Rectangle(Origin(window),SizeOf(window));
                    homeWork=HomeWork(home);
                    int y=native ? 0 : ParkedTop();
                    if(target.Foreground || target.Switching || !target.StillOwned)return;
                    if(!native){
                        SaveRecovery(target,y);
                        // A drag or display change during the write invalidates the
                        // restore point. Sample the new position on the next tick.
                        Rect current;
                        if(target.Foreground || target.Switching || !target.Valid || target.Minimized ||
                            target.Hidden || target.Hung || !Normal(window) ||
                            !GetWindowRect(window,out current) || !current.Equals(home)){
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
                    uint oldDpi=GetDpiForWindow(window);
                    var oldMonitor=MonitorFromWindow(window,2);
                    if(!SetWindowPos(window,IntPtr.Zero,home.left,y,0,0,PositionOnly) ||
                        !CanRestore() || !GetWindowRect(window,out actual) || MonitorFromRect(ref actual,0)!=IntPtr.Zero)
                        throw new InvalidOperationException("게임 창을 화면 밖으로 옮기지 못했습니다.");
                    var client=new Rectangle(Origin(window),SizeOf(window));
                    if(client.Size!=homeClient.Size && (area==null || !area.Fits(client.Size))){
                        if(oldDpi==GetDpiForWindow(window) && oldMonitor==MonitorFromWindow(window,2))
                            throw SizeChanged(homeClient.Size,client.Size);
                        var desired=new Rectangle(client.Location,homeClient.Size);
                        if(!CanRestore() || !AlignClient(window,desired,actual,client) || !CanRestore() ||
                            !GetWindowRect(window,out actual) || MonitorFromRect(ref actual,0)!=IntPtr.Zero)
                            throw new InvalidOperationException("화면 밖 이동 중 게임 영역 크기를 유지하지 못했습니다.");
                        var corrected=SizeOf(window);
                        if(corrected!=homeClient.Size && (area==null || !area.Fits(corrected)))
                            throw new InvalidOperationException("화면 밖 이동 중 게임 영역 크기를 유지하지 못했습니다.");
                        if(recoveryLog!=null)recoveryLog("화면 밖 이동 보정","게임 영역 "+Dimensions(corrected));
                    }
                    // Crash recovery only claims a window at the recorded coordinates.
                    if(ownsRecord && (actual.left!=home.left || actual.top!=y))
                        throw new InvalidOperationException("화면 밖 위치가 복구 기록과 달라 게임 창을 복원합니다.");
                    if(target.Foreground)Restore(area);
                } catch {
                    Restore(area);
                    throw;
                } finally { SetThreadDpiAwarenessContext(dpi); }
            }

            bool CanRestore()
            {
                return owner!=null && owner.StillOwned && !owner.Hidden && !owner.Minimized &&
                    !owner.Hung && !IsZoomed(owner.Window);
            }

            internal void Restore(GameArea area=null)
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
                        // Do not undo an independent user resize while parked.
                        // The run checks that size and stops instead of remapping its keys.
                        var desired=new Rectangle(homeClient.Location,SizeOf(window));
                        restored=RestoreClient(window,CanRestore,home,desired,homeWork,recoveryLog,area);
                    }
                    if(!restored)throw new InvalidOperationException("게임 창을 원위치로 돌리지 못했습니다. 복구를 다시 누르세요.");
                    ReleaseOwner();
                } finally { SetThreadDpiAwarenessContext(dpi); }
            }
        }

        void CheckWindow()
        {
            target.CheckAvailable();
            if(target.Minimized || !Normal(game))
                throw new InvalidOperationException("조준 중 게임 창 상태가 바뀌었습니다. 일반 창 모드와 연결 상태를 확인하세요.");
        }
        internal void PrepareRecovery()
        {
            var dpi=EnterPixels();
            try{
                CheckWindow();
                RestorePixels("자동 복구");
                CheckClientSize("자동 복구 전");
                ResetDelivery();
            }finally{SetThreadDpiAwarenessContext(dpi);}
        }
        void CheckClientSize(string phase)
        {
            CheckWindow();
            area.Observe(SizeOf(game),aim,phase);
        }

        // All rectangles are physical desktop pixels, including negative coordinates.
        // Preserve the saved client point when the frame changes on a different DPI.
        bool BeginMove(Point cursor)
        {
            CheckClientSize("조준 이동 전");
            if(!GetWindowRect(game,out initial))throw new InvalidOperationException("게임 창 위치를 저장하지 못했습니다.");
            var origin=Origin(game);
            initialClient=new Rectangle(origin,clientSize);
            initialWork=HomeWork(initial);
            offset=new Point(origin.X-initial.left,origin.Y-initial.top);
            frameSize=AsRectangle(initial).Size;
            initialDpi=GetDpiForWindow(game);
            initialMonitor=MonitorFromWindow(game,2);
            if(Log!=null)Log("조준 환경","게임 화면 "+DisplayInfo(initialMonitor)+
                " · 커서 화면 "+DisplayInfo(MonitorFromPoint(cursor,2))+" · 창 DPI "+initialDpi+
                " · 원래 창 "+Bounds(initial)+" · 게임 영역 "+XY(origin)+" "+Dimensions(clientSize)+
                " · 시작 좌표 "+XY(aim)+" · 커서 "+XY(cursor));
            // A synchronous log write can outlive a drag or a focus switch.
            // Take a fresh snapshot next time instead of undoing a user's move.
            CheckClientSize("조준 이동 직전");
            Rect current;
            if(!GetWindowRect(game,out current))throw new InvalidOperationException("게임 창 위치를 확인하지 못했습니다.");
            if(current.Equals(initial) && Origin(game)==origin && clientSize==initialClient.Size){
                if(resumeSent>0){
                    if(GetForegroundWindow()==resumeFront)sent=resumeSent;
                    resumeSent=0;
                }
                return true;
            }
            if(Log!=null)Log("조준 이동 대기","이동 전 위치 변경 · "+CurrentGeometry());
            return false;
        }
        bool Place(Point inset,Size outerSize,bool correction,string method)
        {
            bool firstMove=!moved;
            Point origin=expectedOrigin-(Size)inset;
            bool resize=!outerSize.IsEmpty;
            uint flags=resize ? PositionOnly&~1u : PositionOnly;
            string action=correction ? "조준 보정" : "조준 이동";
            string request="요청 창 "+XY(origin)+(resize ? " "+Dimensions(outerSize) : " (크기 유지)")+
                " · 목표 영역 "+XY(expectedOrigin)+" "+Dimensions(clientSize)+
                " · 여백 "+XY(inset)+" ("+method+")";
            Rect actual;
            Point client;
            Size size;
            try{
                if(!SetWindowPos(game,IntPtr.Zero,origin.X,origin.Y,outerSize.Width,outerSize.Height,flags)){
                    int error=Marshal.GetLastWin32Error();
                    throw new InvalidOperationException(action+" 실패 · Win32 "+error);
                }
                moved=true;
                CheckWindow();
                if(!GetWindowRect(game,out actual))throw new InvalidOperationException("이동한 게임 창 위치를 확인하지 못했습니다.");
                client=Origin(game);
                size=SizeOf(game);
                // A larger, temporary DPI resize still gets its one frame correction.
                if(area.Fits(size) || !CrossedDisplay)area.Observe(size,aim);
                lastPlacedSize=size;
            }catch(InvalidOperationException e){
                if(Log!=null)Log(action,(sent+1)+"/4 · "+e.Message+" · "+request+" · "+CurrentGeometry());
                throw;
            }
            bool positionOK=client==expectedOrigin,sizeOK=size==clientSize;
            offset=new Point(client.X-actual.left,client.Y-actual.top);
            frameSize=AsRectangle(actual).Size;
            if(Log!=null && (firstMove || correction || !positionOK || !sizeOK)){
                string result=positionOK ? (sizeOK ? "일치" : "크기 불일치") :
                    (sizeOK ? "위치 불일치" : "위치·크기 불일치");
                Log(action,(sent+1)+"/4 · "+result+" · "+request+" · 실제 창 "+Bounds(actual)+
                    " · 실제 영역 "+XY(client)+" "+Dimensions(size)+" · 창 DPI "+moveDpi+" → "+GetDpiForWindow(game)+
                    " · 도착 화면 "+DisplayInfo(MonitorFromWindow(game,2))+
                    (actual.Equals(initial) && !positionOK ? " · 원래 위치와 동일" : ""));
            }
            return positionOK && sizeOK;
        }
        bool PositionAt(Point cursor)
        {
            // A four-message transfer can cross a display boundary more than once.
            moveMonitor=moved ? MonitorFromWindow(game,2) : initialMonitor;
            moveDpi=moved ? GetDpiForWindow(game) : initialDpi;
            expectedOrigin=DesiredOrigin(cursor,aim);
            string method;
            Point inset=PredictOffset(out method);
            return Place(inset,Size.Empty,false,method);
        }
        bool CorrectFrame()
        {
            // Correct once from the measured frame. A size change is eligible
            // only during our own cross-monitor move, never on a user resize.
            CheckWindow();
            Size current=SizeOf(game),outer=Size.Empty;
            if(area.Fits(current) || current!=lastPlacedSize)area.Observe(current,aim);
            // Windows may have finished adjusting the frame while logging the first move.
            Rect rect;
            if(!GetWindowRect(game,out rect))return false;
            Point client=Origin(game);
            offset=client-(Size)AsRectangle(rect).Location;
            frameSize=AsRectangle(rect).Size;
            if(current==clientSize && client==expectedOrigin){
                lastPlacedSize=current;
                return true;
            }
            if(current!=clientSize){
                if(!CrossedDisplay)return false;
                outer=frameSize+clientSize-current;
                if(outer.Width<=0 || outer.Height<=0)return false;
            }
            // A changed cursor may now require a second monitor transition.
            // A resize calculated for the intermediate DPI cannot follow it.
            IntPtr arrived=MonitorFromWindow(game,2);
            if(arrived!=Destination(offset)){
                if(!outer.IsEmpty)return false;
                moveMonitor=arrived;
                moveDpi=GetDpiForWindow(game);
                string method;
                Point predicted=PredictOffset(out method);
                return Place(predicted,Size.Empty,true,method);
            }
            return Place(offset,outer,true,"이동 후 실측");
        }
        void PositionFailed(long now,IntPtr front,Point cursor,Engine engine)
        {
            var watch=Stopwatch.StartNew();
            int step=Math.Min(sent+1,4);
            schedule.Retry();
            RestorePixels();
            CheckClientSize("조준 복원 후");
            int delay=positionRetry.Failed(now+watch.ElapsedMilliseconds,front,cursor);
            engine.ReportRetry("조준 위치 불일치 "+step+"/4 · 창 복원 완료 · "+
                (delay==0 ? "조준 보류 · 키 입력 유지 · 커서를 옮기거나 창을 전환하세요." :
                "재시도 "+positionRetry.Count+"/3 · "+delay+"ms 후"));
        }

        void PointFailed(long now,long elapsed,int error,Engine engine,IntPtr front)
        {
            int step=sent+1;
            schedule.Retry();
            if(target.Minimized)return; // Restore the temporary offset when the window returns.
            if(error==0 || error==1460)target.CheckAvailable();
            var restoring=Stopwatch.StartNew();
            RestorePixels("조준 좌표 "+step+"/4 응답 실패");
            if(!target.Valid || target.Hidden || target.Hung || !Normal(game))
                throw new InvalidOperationException("좌표 전달 실패 · 게임 창 상태 변경 · Win32 "+error);
            area.Observe(SizeOf(game),aim,"좌표 전달 실패 후");
            // Save progress only for a retryable message failure after a safe
            // restore. Even an exhausted retry can resume if this context survives.
            if((error==0 || error==1460) && step>1 && front!=IntPtr.Zero && front!=game && front==GetForegroundWindow()){
                resumeSent=step-1;
                resumeFront=front;
            }
            engine.ReportRetry(pointRetry.Failed("조준 좌표 "+step+"/4",error,
                now+restoring.ElapsedMilliseconds,elapsed));
        }

        void SendPoint(long now,Stopwatch attempt,Engine engine,IntPtr front)
        {
            int error;
            long started=attempt.ElapsedMilliseconds;
            if(!TrySendPoint(game,aim,out error)){
                long elapsed=attempt.ElapsedMilliseconds;
                PointFailed(now+elapsed,elapsed-started,error,engine,front);
                return;
            }
            sent++;
            nextStep=now+35;
        }

        bool CanContinue(IntPtr front,out Point cursor)
        {
            string reason=GetCursorPos(out cursor) ? TransferBlock(front,cursor) : "커서 위치 미확인";
            if(reason==null)return true;
            schedule.Retry();
            RestorePixels(reason);
            return false;
        }
        bool StillAligned(long now,IntPtr front,Point cursor,Engine engine)
        {
            CheckWindow();
            Size size=SizeOf(game);
            if(area.Fits(size) && Origin(game)==expectedOrigin){
                area.Observe(size,aim);
                return true;
            }
            if(Log!=null)Log("조준 이동 후 변경","전달 "+sent+"/4 · 목표 영역 "+XY(expectedOrigin)+" "+
                Dimensions(clientSize)+" · "+CurrentGeometry());
            area.Observe(size,aim);
            PositionFailed(now,front,cursor,engine);
            return false;
        }
        void CompleteMove(Engine engine)
        {
            // Only learn from a verified delivery that also restores successfully.
            FrameContext frame=new FrameContext();
            IntPtr arrived=MonitorFromWindow(game,2);
            bool learn=arrived!=initialMonitor && TryFrame(arrived,out frame) && frame.Dpi==GetDpiForWindow(game);
            Point measured=offset;
            RestorePixels();
            CheckClientSize("조준 복원 후");
            if(learn)frames.Remember(frame,measured);
            schedule.Delivered();
            Updates++;
            if(positionRetry.Count>0)engine.ReportRetry("조준 위치 재확인 성공 · 창 복원 완료",true);
            positionRetry.Reset();
            if(pointRetry.Count>0)engine.ReportRetry("조준 좌표 전달 성공 · 재시도 "+pointRetry.Count+"회",true);
            pointRetry.Reset();
        }

        internal void Tick(long now,Engine engine)
        {
            if(!engine.GameSize.IsEmpty)area=engine.Area;
            if(resumeSent>0 && (target.Minimized || GetForegroundWindow()!=resumeFront || target.Hidden || !target.Valid))
                resumeSent=0;
            if(target.Minimized || engine.RecoveryPending)return;
            var dpi=EnterPixels();
            try{
                target.CheckAvailable();
                IntPtr front=GetForegroundWindow();
                if(front==game){pointRetry.Reset();positionRetry.Reset();}
                Point cursor=Point.Empty;
                bool hasCursor=front!=game && GetCursorPos(out cursor);
                bool overGame=hasCursor && GetAncestor(WindowFromPoint(cursor),2)==game;
                if(overGame)resumeSent=0;
                string block=front==game ? "게임 복귀" : !hasCursor ? "커서 위치 미확인" :
                    overGame ? "커서가 게임 창 위로 이동" : schedule.Pending ? TransferBlock(front,cursor) : null;
                IntPtr eligible=schedule.Pending && block==null ? front : IntPtr.Zero;
                if(!schedule.CanTransfer(now,front==game,overGame,eligible)){
                    RestorePixels(block ?? "활성 창 전환 대기");
                    return;
                }
                if(now<nextStep || !pointRetry.Ready(now) || target.Minimized)return;
                if(moved && !StillAligned(now,front,cursor,engine))return;
                if(sent==4){
                    CompleteMove(engine);
                    return;
                }
                var attempt=Stopwatch.StartNew();
                if(!moved){
                    if(!positionRetry.Ready(now,front,cursor)){
                        CheckClientSize("조준 대기 중");
                        return;
                    }
                    if(!engine.SyncGameWindow(now) || !CanContinue(front,out cursor))return;
                    if(!BeginMove(cursor)){
                        schedule.Retry();
                        return;
                    }
                }
                // Check again after synchronous notifications and diagnostic writes.
                if(!CanContinue(front,out cursor))return;
                if(!PositionAt(cursor)){
                    if(!CanContinue(front,out cursor))return;
                    expectedOrigin=DesiredOrigin(cursor,aim);
                    if(!CorrectFrame()){
                        PositionFailed(now+attempt.ElapsedMilliseconds,front,cursor,engine);
                        return;
                    }
                }
                if(!CanContinue(front,out cursor) || !StillAligned(now+attempt.ElapsedMilliseconds,front,cursor,engine))return;
                SendPoint(now,attempt,engine,front);
            }catch(TransientInputException e){
                // Keep the temporary origin until the same window can safely be restored.
                schedule.Retry();
                engine.WaitForRecovery(now,e);
            }catch(InvalidOperationException e){
                // The user can minimize mid-transfer. Wait for a normal window
                // before restoring its transient position, and never fake delivery.
                if(Log!=null)Log("조준 확인 실패",e.Message+" · "+CurrentGeometry());
                if(!target.Minimized || target.Hidden || !target.Valid || target.Hung)throw;
                schedule.Retry();
            }finally{SetThreadDpiAwarenessContext(dpi);}
        }
        internal void Restore()
        {
            resumeSent=0;
            if(!moved)return;
            var dpi=EnterPixels();
            try { RestorePixels(); }
            finally { SetThreadDpiAwarenessContext(dpi); }
        }
        bool CanRestoreAim()
        {
            return target.StillOwned && !target.Hidden && !target.Minimized && !target.Hung && !IsZoomed(game);
        }
        void RestorePixels(string interrupted=null)
        {
            int delivered=sent;
            sent=0;
            nextStep=0;
            if(!moved)return;
            if(!CanRestoreAim())
                throw new InvalidOperationException("창 상태 변경으로 위치 복구 실패 · 원래 창 "+Bounds(initial)+" · "+CurrentGeometry());
            var desired=initialClient;
            Size current=SizeOf(game);
            if(area.Fits(current) || (current!=lastPlacedSize && current!=clientSize))desired.Size=current;
            if(!RestoreClient(game,CanRestoreAim,initial,desired,initialWork,Log,area))
                throw new InvalidOperationException("창 위치 복구 실패 · 원래 창 "+Bounds(initial)+" · "+CurrentGeometry());
            moved=false;
            if(Log!=null)Log("조준 복원",(interrupted==null ? "" : "전달 중단 · "+interrupted+" · ")+
                "전달 "+delivered+"/4 · 원래 창 "+Bounds(initial)+" · "+CurrentGeometry("복원 창"));
        }
    }
}
