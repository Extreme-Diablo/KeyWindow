using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace KeyWindow
{
    internal sealed partial class AimSession
    {
        internal sealed partial class Parking
        {
            [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
            [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
            [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
            [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);

            readonly string gameProcess;
            string recoveryFile;
            Action<string,string> recoveryLog;
            bool ownsRecord;
            internal bool RecoveryPending { get; private set; }
            internal string RecoveryError { get; private set; }

            internal Parking() : this("Diablo IV") { }
            internal Parking(string processName) { gameProcess=processName; }

            internal void EnableRecovery(string statePath,Action<string,string> write)
            {
                recoveryLog=write;
                recoveryFile=Path.ChangeExtension(statePath,".recovery");
                RecoveryPending=File.Exists(recoveryFile);
                RecoverPending();
            }

            void RecoveryFailed(string message)
            {
                if(RecoveryError==message)return;
                RecoveryError=message;
                recoveryLog("비정상 종료 복구 실패",message);
            }

            // The private record belongs to one specific move, never to an INI or title.
            // A forced exit before File.Move leaves the game where it was.
            void SaveRecovery(Target target,int parkedY)
            {
                if(recoveryFile==null)return;
                if(RecoveryPending)throw new InvalidOperationException("이전 게임 창의 복구가 끝난 뒤 다시 시도하세요.");
                string temp=recoveryFile+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    uint pid;
                    uint tid=GetWindowThreadProcessId(target.Window,out pid);
                    if(tid==0 || pid!=target.Pid)throw new InvalidOperationException("게임 창이 변경되었습니다.");
                    long start;
                    using(var process=Process.GetProcessById((int)pid)){
                        if(!string.Equals(process.ProcessName,gameProcess,StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("게임 프로세스가 변경되었습니다.");
                        start=process.StartTime.ToFileTimeUtc();
                    }
                    string record=string.Format(CultureInfo.InvariantCulture,
                        "KeyWindowParking/2 {0} {1} {2} {3} {4} {5} {6} {7} {8} {9} {10} {11} {12} {13} {14}",
                        pid,start,target.Window.ToInt64(),tid,home.left,home.top,home.right,home.bottom,parkedY,
                        homeClient.Left-home.left,homeClient.Top-home.top,homeWork.Left,homeWork.Top,homeWork.Width,homeWork.Height);
                    File.WriteAllText(temp,record,new UTF8Encoding(false));
                    File.Move(temp,recoveryFile);
                    ownsRecord=true;
                    RecoveryError=null;
                }catch(Exception e){
                    RecoveryFailed("복구 정보를 저장할 수 없어 창을 옮기지 않았습니다. "+e.Message);
                    throw new InvalidOperationException(RecoveryError,e);
                }finally{
                    try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){ }catch(UnauthorizedAccessException){ }
                }
            }

            void ReleaseOwner()
            {
                owner=null;
                if(!ownsRecord)return;
                ownsRecord=false;
                ClearRecord();
            }

            void ClearRecord()
            {
                try{
                    File.Delete(recoveryFile);
                    RecoveryPending=false;
                    RecoveryError=null;
                }catch(Exception e){
                    RecoveryPending=true;
                    RecoveryFailed("게임 창 복구 기록을 지울 수 없습니다. "+e.Message);
                }
            }

            // A stale HWND or a recycled process ID must never move a different window.
            sealed class SavedMove
            {
                internal uint Pid,Tid;
                internal IntPtr Window;
                internal long Started;
                internal Rect Home;
                internal Rectangle Work;
                internal Size Offset;
                internal int ParkedY;
                internal static SavedMove Read(string file)
                {
                    if(new FileInfo(file).Length>512)return null;
                    string[] parts=File.ReadAllText(file).Split(' ');
                    bool legacy=parts.Length==10 && parts[0]=="KeyWindowParking/1";
                    if(!legacy && (parts.Length!=16 || parts[0]!="KeyWindowParking/2"))return null;
                    long[] v=new long[parts.Length];
                    for(int i=1;i<parts.Length;i++)
                        if(!long.TryParse(parts[i],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out v[i]) ||
                            (i>=5 && (v[i]<-10000000 || v[i]>10000000)))return null;
                    if(v[1]<=0 || v[1]>int.MaxValue || v[2]<=0 || v[3]<=0 || v[3]>uint.MaxValue ||
                        v[4]<=0 || v[4]>uint.MaxValue || v[7]<=v[5] || v[8]<=v[6] ||
                        v[7]-v[5]>65536 || v[8]-v[6]>65536)return null;
                    var move=new SavedMove{Pid=(uint)v[1],Started=v[2],Window=new IntPtr(unchecked((int)v[3])),
                        Tid=(uint)v[4],Home=new Rect{left=(int)v[5],top=(int)v[6],right=(int)v[7],bottom=(int)v[8]},
                        ParkedY=(int)v[9]};
                    if(!legacy){
                        if(v[10]<0 || v[10]>=v[7]-v[5] || v[11]<0 || v[11]>=v[8]-v[6] ||
                            v[14]<=0 || v[15]<=0)return null;
                        move.Offset=new Size((int)v[10],(int)v[11]);
                        move.Work=new Rectangle((int)v[12],(int)v[13],(int)v[14],(int)v[15]);
                    }
                    return move;
                }
                internal bool SameWindow()
                {
                    uint pid;
                    return GetWindowThreadProcessId(Window,out pid)==Tid && pid==Pid && GetAncestor(Window,2)==Window;
                }
                internal bool Matches(string processName)
                {
                    if(!SameWindow())return false;
                    try{
                        using(var process=Process.GetProcessById((int)Pid))
                            return string.Equals(process.ProcessName,processName,StringComparison.OrdinalIgnoreCase) &&
                                process.StartTime.ToFileTimeUtc()==Started;
                    }catch(ArgumentException){return false;} // Process exited while checking its creation time.
                }
            }

            internal void RecoverPending()
            {
                if(!RecoveryPending || Parked || ownsRecord)return;
                try{
                    var saved=SavedMove.Read(recoveryFile);
                    if(saved==null || !saved.Matches(gameProcess)){
                        ClearRecord();
                        if(!RecoveryPending)recoveryLog("복구 기록 폐기","기록이 손상되었거나 이전 게임 창이 닫혔습니다.");
                        return;
                    }
                    var window=saved.Window;
                    // Never unminimize a window the user minimized in Windows.
                    if(IsIconic(window) || !IsWindowVisible(window))return;
                    if(IsHungAppWindow(window))throw new InvalidOperationException("게임 창이 응답하지 않습니다.");
                    var dpi=EnterPixels();
                    try{
                        Rect current;
                        if(!GetWindowRect(window,out current))throw new InvalidOperationException("게임 창 위치를 확인하지 못했습니다.");
                        if(MonitorFromRect(ref current,0)!=IntPtr.Zero || current.left!=saved.Home.left ||
                            current.top!=saved.ParkedY || !Normal(window)){
                            ClearRecord();
                            if(!RecoveryPending)recoveryLog("복구 기록 폐기","게임 창이 이미 복구되었거나 위치가 변경되었습니다.");
                            return;
                        }
                        // Older records have only the outer rectangle. Use the current
                        // frame inset and fit the position to the available desktop.
                        Size inset=saved.Offset;
                        if(saved.Work.IsEmpty){
                            var origin=Origin(window);
                            inset=new Size(origin.X-current.left,origin.Y-current.top);
                        }
                        var destination=new Rectangle(AsRectangle(saved.Home).Location+inset,SizeOf(window));
                        Func<bool> owned=()=>saved.SameWindow() && !IsIconic(window) && IsWindowVisible(window) &&
                            !IsHungAppWindow(window) && Normal(window);
                        if(!owned())return;
                        if(!RestoreClient(window,owned,saved.Home,destination,saved.Work,recoveryLog))
                            throw new InvalidOperationException("게임 창을 화면으로 복구하지 못했습니다.");
                        recoveryLog("비정상 종료 복구","화면 밖 게임 창 복구 · PID="+saved.Pid);
                        ClearRecord();
                    }finally{SetThreadDpiAwarenessContext(dpi);}
                }catch(FileNotFoundException){RecoveryPending=false;RecoveryError=null;}
                catch(Exception e){RecoveryFailed(e.Message);}
            }
        }
    }
}
