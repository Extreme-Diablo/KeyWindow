using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KeyWindow
{
    // Only simulated replies, private receivers and non-activating forms. No network or shell.
    internal static class UpdateTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetWindowLongW")]
        static extern int GetWindowLong(IntPtr window,int index);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr window,uint command);
        static readonly Version newer=new Version(GitHubRelease.Current.Major+1,0,0);
        static T Get<T>(MainForm f,string field){return (T)typeof(MainForm).GetField(field,Private).GetValue(f);}
        static void Call(MainForm f,string method,params object[] args){typeof(MainForm).GetMethod(method,Private).Invoke(f,args);}
        static void Check(bool ok,string label)
        {
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static string Json(string tag)
        {
            return "{\"html_url\":\"https://example.invalid/\",\"tag_name\":\""+tag+
                "\",\"prerelease\":false,\"draft\":false,\"body\":\"v99.9.9\"}";
        }
        static Version Parse(string data){return GitHubRelease.Read(Encoding.UTF8.GetBytes(data));}
        static void Format()
        {
            var version=Parse(Json("v10.0.0"));
            Check(version>Parse(Json("v9.9.9")) && Parse(Json("v1.10.0"))>Parse(Json("v1.9.9")) &&
                Parse(Json("v"+BuildVersion.Number))==GitHubRelease.Current,"Compare numeric tag components against the EXE version");
            Check(GitHubRelease.Page(version)=="https://github.com/Extreme-Diablo/KeyWindow/releases/tag/v10.0.0",
                "The release page always uses the project and canonical tag, ignoring remote URLs");
            foreach(var bad in new[]{"null","{","{}",Json("v1"),Json("v1.2"),Json("v1.2.3.4"),Json("v1.02.3"),
                Json("v1.2.3-beta"),Json("V1.2.3"),Json("v1.2.3/../../"),Json("v1.2.3").Replace("draft\":false","draft\":true"),
                Json("v1.2.3").Replace("prerelease\":false","prerelease\":true")}){
                try{Parse(bad);}
                catch(InvalidDataException){continue;}
                catch(SerializationException){continue;}
                throw new Exception("Accepted invalid release "+bad);
            }
            Check(true,"Ignore malformed data, draft or preview releases and noncanonical tags");
        }
        static void Prompts()
        {
            int opens=0;
            string url=null;
            Action<string> open=page=>{url=page;opens++;};
            foreach(var version in new[]{GitHubRelease.Current,new Version(0,0,1),newer,newer})
            using(var dialog=new UpdateResultForm(version,open)){
                dialog.Opacity=0;
                dialog.Show();
                const int appWindow=0x40000,toolWindow=0x80,noActivate=0x08000000;
                int style=GetWindowLong(dialog.Handle,-20);
                Check(dialog.ShowInTaskbar && dialog.Owner==null && GetWindow(dialog.Handle,4)==IntPtr.Zero &&
                    (style&(appWindow|toolWindow|noActivate))==appWindow,
                    "The update result can be selected in Alt+Tab");
                var labels=dialog.Controls.OfType<Label>().Select(l=>l.Text).ToArray();
                var yes=dialog.Controls.OfType<Button>().SingleOrDefault(b=>b.Text=="예");
                Check(labels.Contains("현재 버전") && labels.Contains("최신 버전") &&
                    labels.Contains("다운로드 페이지를 여시겠습니까?")==(version==newer),
                    "Use plain version labels and offer the download page only for a newer version");
                Check(labels.Contains(BuildVersion.Number) && labels.Contains(version.ToString()) &&
                    (yes!=null)==(version==newer) && !dialog.Modal && !dialog.ContainsFocus,
                    "Both versions are visible and only upgrades offer a browser action for "+version);
                if(yes!=null && url=="declined")yes.PerformClick();
                else{
                    dialog.CancelButton.PerformClick();
                    Check(opens==0 && dialog.IsDisposed,"Closing a result leaves the browser alone");
                    if(yes!=null)url="declined";
                }
            }
            Check(opens==1 && url==GitHubRelease.Page(newer),"Only explicit acceptance opens the matching release once");
        }
        static void Query(MainForm form,bool manual,Func<CancellationToken,Task<Version>> lookup)
        {
            form.UpdateLookup=lookup;
            form.CheckForUpdates(manual);
        }
        static void Wait(MainForm form)
        {
            var task=Get<Task<Version>>(form,"updateQuery");
            if(task==null || !SpinWait.SpinUntil(()=>task.IsCompleted,3000))throw new Exception("No update reply");
        }
        static void Flow()
        {
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm()){
                Get<System.Windows.Forms.Timer>(form,"timer").Stop();
                Call(form,"BuildTrayMenu");
                var item=Get<ToolStripMenuItem>(form,"updateItem");
                Call(form,"RefreshTrayMenu",0L);
                Check(item.Enabled && item.Text=="업데이트 확인" && Get<Task<Version>>(form,"updateQuery")==null,
                    "A private form and its menu never perform a startup check");
                int prompts=0;
                Version seen=null;
                Action<Version> present=version=>{prompts++;seen=version;};
                foreach(var version in new[]{GitHubRelease.Current,new Version(0,1,0),null}){
                    foreach(bool manual in new[]{false,true}){
                        int before=prompts;
                        Query(form,manual,token=>{
                            if(version==null)throw new TimeoutException();
                            return Task.FromResult(version);
                        });
                        Wait(form);
                        form.PollUpdate(true,present);
                        bool expected=manual && version!=null;
                        Check(prompts==before+(expected ? 1 : 0) && (!expected || seen==version),
                            "Only successful manual checks report a non-upgrade, manual="+manual+", version="+version);
                    }
                }
                var reply=new TaskCompletionSource<Version>();
                int requests=0,ui=Thread.CurrentThread.ManagedThreadId;
                Query(form,false,token=>{
                    if(Thread.CurrentThread.ManagedThreadId==ui)throw new Exception("UI thread blocked");
                    Interlocked.Increment(ref requests);
                    return reply.Task;
                });
                var pending=Get<Task<Version>>(form,"updateQuery");
                Query(form,true,token=>Task.FromResult(newer));
                Call(form,"RefreshTrayMenu",0L);
                Check(pending==Get<Task<Version>>(form,"updateQuery") && !item.Enabled && item.Text.Contains("확인 중"),
                    "An in-flight check disables the menu and coalesces another request");
                form.Display(TestProfiles.WithRules(),null);
                typeof(MainForm).GetField("target",Private).SetValue(form,Target.ForTest(receiver.Handle));
                form.SampleControls(true,k=>false,0);
                form.SampleControls(true,k=>k==Keys.F1,20);
                var engine=Get<Engine>(form,"engine");
                reply.SetResult(newer);
                Wait(form);
                int count=prompts;
                form.PollUpdate(true,present);
                Call(form,"RefreshTrayMenu",1000L);
                Check(requests==1 && engine.Running && engine.FourHeld && item.Enabled && item.Text.Contains("결과") &&
                    prompts==count,"A completed check cannot interrupt running input");
                Call(form,"ToggleTrayPause",1100L);
                form.PollUpdate(true,present);
                Check(engine.Running && !engine.FourHeld && prompts==count,"A tray pause does not release an update prompt");
                Get<ToolStripMenuItem>(form,"stopItem").PerformClick();
                var returning=typeof(MainForm).GetField("pendingReturn",Private);
                returning.SetValue(form,Activator.CreateInstance(returning.FieldType,true));
                try{form.PollUpdate(true,present);}
                finally{returning.SetValue(form,null);}
                form.PollUpdate(false,present);
                form.Enabled=false;
                form.PollUpdate(true,present);
                form.Enabled=true;
                Check(!engine.Running && prompts==count,"Wait for the return key, other dialogs and focus before presenting");
                form.PollUpdate(true,present);
                form.PollUpdate(true,present);
                Check(prompts==count+1 && seen==newer && !Get<bool>(form,"busy") && !form.Visible,
                    "An idle helper consumes the pending result exactly once without restart");
            }
        }
        static void ManualDuringRun()
        {
            foreach(string stop in new[]{"key","timer","tray"})
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm()){
                Get<System.Windows.Forms.Timer>(form,"timer").Stop();
                var profile=TestProfiles.WithRules();
                profile.MinPress=profile.MaxPress=20;
                var sequence=new KeySequence{Slot=1,Trigger=Keys.F5,Steps={
                    new SequenceStep{Key=Keys.A,WaitMs=100},new SequenceStep{Key=Keys.B,WaitMs=100}}};
                profile.Sequences.Add(sequence);
                form.Display(profile,null);
                typeof(MainForm).GetField("target",Private).SetValue(form,Target.ForTest(receiver.Handle));
                form.WindowState=FormWindowState.Minimized;
                Call(form,"BuildTrayMenu");
                Call(form,"ScheduleAfter",15,0L);
                form.SampleControls(true,k=>false,0);
                form.SampleControls(true,k=>k==Keys.F1 || k==Keys.F5,20);
                Application.DoEvents();
                var engine=Get<Engine>(form,"engine");
                var schedule=Get<StopSchedule>(form,"schedule");
                var item=Get<ToolStripMenuItem>(form,"updateItem");
                var front=Target.GetForegroundWindow();
                var calls=0;
                form.UpdateLookup=token=>{Interlocked.Increment(ref calls);return Task.FromResult(newer);};
                if(stop=="tray"){
                    form.CheckForUpdates(false);
                    Wait(form);
                    form.PollUpdate(false,form.ShowUpdate);
                    Call(form,"ToggleTrayPause",25L);
                    Check(Get<UpdateResultForm>(form,"updateResult")==null,"An automatic upgrade waits during input");
                }
                Call(form,"RefreshTrayMenu",30L);
                Check(engine.Running && schedule.Armed && item.Enabled,"Manual update is available during "+stop+" stop test");
                item.PerformClick();
                if(stop!="tray")Wait(form);
                form.PollUpdate(false,form.ShowUpdate);
                Application.DoEvents();
                var view=Get<UpdateResultForm>(form,"updateResult");
                Check(view!=null && view.Visible && !view.Modal && view.Owner==null && !view.ContainsFocus &&
                    Target.GetForegroundWindow()==front && !form.Visible && form.Enabled && !Get<bool>(form,"busy") &&
                    form.WindowState==FormWindowState.Minimized && calls==1,
                    "A single manual result opens without restoring the helper, disabling it or changing focus");
                if(stop=="key"){
                    form.SampleControls(true,k=>k==Keys.F2,40);
                    Check(!engine.Running && view.Visible,"The first stop edge after showing the result is honored");
                }else{
                    if(stop=="tray"){
                        Check(!engine.FourHeld && Get<bool>(form,"trayPaused"),"A requested result preserves the tray pause");
                        Call(form,"ToggleTrayPause",40L);
                    }
                    int before=engine.Count;
                    foreach(long now in new long[]{60,200,240,700,750})form.SampleControls(true,k=>false,now);
                    Application.DoEvents();
                    Check(view.Visible && engine.FourHeld && engine.Count>before && engine.PressCount(Keys.B)>0 &&
                        engine.IsSequenceRunning(sequence) && schedule.Armed &&
                        (int)typeof(ReceiverForm).GetField("hits",Private).GetValue(receiver)==engine.Count,
                        "Held, repeating and sequence keys reach the private receiver with the result open");
                    if(stop=="timer"){
                        form.SampleControls(true,k=>false,900019);
                        Check(engine.Running,"The original timer has not expired early");
                        form.SampleControls(true,k=>false,900020);
                        Check(!engine.Running && view.Visible,"The original scheduled stop runs with a result open");
                    }else{
                        Call(form,"RefreshTrayMenu",800L);
                        item.PerformClick();
                        Wait(form);
                        form.PollUpdate(false,form.ShowUpdate);
                        Check(view.IsDisposed && calls==2,"A second check replaces the old result");
                        view=Get<UpdateResultForm>(form,"updateResult");
                        Get<ToolStripMenuItem>(form,"stopItem").PerformClick();
                        Check(!engine.Running && view.Visible,"Tray stop remains available while the result is open");
                    }
                }
                Check(!schedule.Armed && !engine.FourHeld,"Stopping releases the held key and clears the schedule");
                if(stop=="timer")form.Dispose();
                else view.CancelButton.PerformClick();
                Check(view.IsDisposed && Get<UpdateResultForm>(form,"updateResult")==null,
                    "Result references are cleared on dismissal or helper shutdown");
            }
        }
        static void Failures()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","build","updates-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            using(var receiver=new ReceiverForm())
            using(var form=new MainForm(Path.Combine(root,"KeyWindow.state"))){
                Get<System.Windows.Forms.Timer>(form,"timer").Stop();
                Call(form,"BuildTrayMenu");
                form.Display(TestProfiles.WithRules(),null);
                typeof(MainForm).GetField("target",Private).SetValue(form,Target.ForTest(receiver.Handle));
                int prompts=0,problems=0;
                form.ProblemReported+=delegate{problems++;};
                Action<Version> present=v=>{prompts++;};
                Query(form,true,token=>{throw new TimeoutException();});
                Call(form,"ScheduleAfter",15,0L);
                form.SampleControls(true,k=>false,0);
                form.SampleControls(true,k=>k==Keys.F1,20);
                var engine=Get<Engine>(form,"engine");
                var schedule=Get<StopSchedule>(form,"schedule");
                Wait(form);
                form.PollUpdate(true,present);
                form.SampleControls(true,k=>false,100);
                Check(engine.Running && engine.FourHeld && engine.FourCount==1 && schedule.Armed &&
                    prompts==0 && problems==0 && !form.Visible,"Timeout preserves held input and the scheduled deadline");
                Call(form,"RefreshTrayMenu",100L);
                Get<ToolStripMenuItem>(form,"stopItem").PerformClick();
                form.PollUpdate(true,present);
                Check(prompts==0 && Get<string>(form,"lastInputError")==null,
                    "A failed manual request leaves no warning or deferred result after stop");
                Query(form,false,token=>Task.FromResult(newer));
                Wait(form);
                form.PollUpdate(true,v=>{throw new InvalidOperationException("mock dialog");});
                form.OpenRelease(GitHubRelease.Page(newer),page=>{throw new IOException("mock browser");});
                form.PollUpdate(true,present);
                Check(!Get<bool>(form,"busy") && prompts==0 && problems==0 && Get<string>(form,"lastInputError")==null,
                    "Prompt and browser failures release the UI without notifications or input errors");
                Query(form,true,token=>Task.FromResult(GitHubRelease.Current));
                Wait(form);
                form.PollUpdate(true,present);
                Check(prompts==1,"The next manual check works after failures");
                using(var started=new ManualResetEventSlim()){
                    Query(form,false,token=>{
                        token.Register(()=>{throw new IOException("mock cancel");});
                        started.Set();
                        return Task.Delay(3000,token).ContinueWith(task=>newer);
                    });
                    if(!started.Wait(3000))throw new Exception("Cancellation test did not start");
                    form.Dispose();
                }
            }
            var logs=Directory.GetFiles(Path.Combine(root,"log"),"*.log");
            string text="";
            foreach(string log in logs)text+=File.ReadAllText(log);
            Check(text.Contains("[업데이트 확인] 수동 조회 실패 · 시간 초과") &&
                text.Contains("[업데이트 확인] 결과 표시 실패") && text.Contains("[업데이트 확인] 브라우저 열기 실패") &&
                text.Contains("[업데이트 확인] 조회 취소 실패") && !text.Contains("[오류]"),
                "Lookup, UI, shell and cancellation errors are confined to the update log");
            foreach(string log in logs)File.Delete(log);
            Directory.Delete(Path.Combine(root,"log"));
            Directory.Delete(root);
        }
        static void Closing()
        {
            var stopped=new TaskCompletionSource<Version>();
            using(var started=new ManualResetEventSlim()){
                using(var form=new MainForm()){
                    Query(form,true,token=>{
                        token.Register(()=>stopped.TrySetCanceled());
                        started.Set();
                        return stopped.Task;
                    });
                    if(!started.Wait(3000))throw new Exception("Worker did not start");
                }
                Check(stopped.Task.IsCanceled,"Closing the helper cancels the outstanding check");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Format();Prompts();Flow();ManualDuringRun();Failures();Closing();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
