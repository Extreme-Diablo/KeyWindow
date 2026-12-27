using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    // Each launch uses a private state file and an invisible window with a real handle.
    internal static class SessionTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
        static T Field<T>(MainForm f,string name)
        {
            return (T)typeof(MainForm).GetField(name,Private).GetValue(f);
        }
        static MainForm Launch(string state)
        {
            var f=new MainForm(state);
            Field<Timer>(f,"timer").Stop();
            if(f.Handle==IntPtr.Zero || f.Visible)throw new Exception("Expected a hidden test window");
            return f;
        }
        static void Check(bool ok,string description)
        {
            if(!ok)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static bool Near(Point a,Point b)
        {
            return Math.Abs(a.X-b.X)<=1 && Math.Abs(a.Y-b.Y)<=1;
        }
        static bool DefaultLoaded(MainForm f)
        {
            return f.Text==Profile.Default().Name && f.ReadEditor().Start==Keys.F1 &&
                Field<Target>(f,"target")==null && !Field<Button>(f,"run").Enabled;
        }
        static void Test(string state,string first,string second)
        {
            var profile=Profile.Default();
            profile.Start=Keys.F8;
            profile.Save(first);
            byte[] original=File.ReadAllBytes(first);
            Point expected;
            using(var receiver=new ReceiverForm())
            using(var form=Launch(state))
            {
                Check(DefaultLoaded(form),"First launch uses the default profile without a target");
                Field<CheckBox>(form,"autoPark").Checked=true;
                Field<Choice>(form,"parkMode").SelectedIndex=1;
                var area=Screen.PrimaryScreen.WorkingArea;
                expected=new Point(area.X+Math.Min(32,Math.Max(0,area.Width-form.Width)),
                                   area.Y+Math.Min(48,Math.Max(0,area.Height-form.Height)));
                form.Location=expected;
                form.Display(Profile.Read(first),first);
                typeof(MainForm).GetField("target",Private).SetValue(form,Target.ForTest(receiver.Handle));
                form.SampleControls(true,k=>false,0);
                form.SampleControls(true,k=>k==Keys.F8,10);
                Check(Field<Engine>(form,"engine").Running,"Started only the private receiver before exit");
                form.Close();
                Check(File.Exists(state),"Closing writes the session file");
                Check(File.ReadAllLines(state)[3]==Path.GetFileName(first),"Same-folder profile uses only the file name");
            }
            using(var form=Launch(state))
            {
                Check(Near(form.Location,expected),"Restore the closed window location");
                Check(Field<CheckBox>(form,"autoPark").Checked && Field<Choice>(form,"parkMode").SelectedIndex==1,
                    "Restore the automatic minimization checkbox and selected method together");
                Check(form.Text==Path.GetFileNameWithoutExtension(first) && form.ReadEditor().Start==Keys.F8,
                    "Restore Unicode INI path with dots, spaces and equals sign");
                Check(Field<Target>(form,"target")==null && Field<Engine>(form,"engine")==null &&
                    !Field<Button>(form,"run").Enabled,"Never restore a target or start a run");
                var before=File.ReadAllBytes(state);
                form.WriteFile(second);
                FormClosingEventHandler cancel=delegate(object sender,FormClosingEventArgs e){e.Cancel=true;};
                form.FormClosing+=cancel;
                form.Close();
                form.FormClosing-=cancel;
                Check(!form.IsDisposed && before.SequenceEqual(File.ReadAllBytes(state)),
                    "Cancelled close does not commit session state");
                form.Close();
            }
            Check(original.SequenceEqual(File.ReadAllBytes(first)),"Remembering the INI does not modify the source");
            var edited=Profile.Read(second);
            edited.Start=Keys.F10;
            edited.Save(second);
            using(var form=Launch(state))
            {
                Check(form.Text==Path.GetFileNameWithoutExtension(second) && form.ReadEditor().Start==Keys.F10,
                    "Save As remembers the new path and reads current disk contents");
                form.Display(Profile.Empty(),null);
                form.Location=new Point(SystemInformation.VirtualScreen.Left-5000,SystemInformation.VirtualScreen.Top-5000);
                form.Close();
            }
            using(var form=Launch(state))
            {
                Check(form.Text==Path.GetFileNameWithoutExtension(second),"New unsaved profile keeps the last real INI");
                Check(Screen.AllScreens.Any(s=>s.WorkingArea.Contains(new Point(form.Left+form.Width/2,form.Top+12))),
                    "An off-screen location restores with a reachable title bar");
                form.Close();
            }
            File.Delete(second);
            using(var form=Launch(state))
            {
                Check(DefaultLoaded(form) && !File.Exists(second),"Missing INI falls back without recreating it");
                form.Display(Profile.Read(first),first);
                form.Close();
            }
            File.WriteAllText(first,"[SETTING]\r\nKeyStart=bad-key");
            using(var form=Launch(state))
            {
                Check(DefaultLoaded(form),"Invalid INI falls back to safe defaults");
                form.Close();
            }
            File.WriteAllText(state,"invalid session data");
            using(var form=Launch(state))
            {
                Check(DefaultLoaded(form),"Corrupt session data does not prevent startup");
                form.Close();
            }
        }
        static void RemoveLogs(string dir)
        {
            string log=Path.Combine(dir,"log");
            if(!Directory.Exists(log))return;
            foreach(string file in Directory.GetFiles(log,"*.log"))File.Delete(file);
            Directory.Delete(log,false);
        }
        static void PortablePaths(string dir)
        {
            string oldRoot=Path.Combine(dir,"Input"), newRoot=Path.Combine(dir,"KeyWindow");
            string relative=Path.Combine("ini","한글 설정 #1 %20.ini");
            string ini=Path.Combine(oldRoot,relative), state=Path.Combine(oldRoot,"KeyWindow.state");
            Directory.CreateDirectory(Path.GetDirectoryName(ini));
            try
            {
                var profile=Profile.Default();
                profile.Start=Keys.F9;
                profile.Save(ini);
                var original=File.ReadAllBytes(ini);
                File.WriteAllLines(state,new[]{"KeyWindow/1","-125","34",ini});
                var session=WindowSession.Read(state);
                Check(session.LastIni==ini,"Read legacy absolute INI path");
                Check(!session.AutoPark && !session.NativeMinimize,"Four-line state defaults to off-screen mode with automation off");
                session.Save(state);
                Check(File.ReadAllLines(state).SequenceEqual(new[]{"KeyWindow/1","-125","34",relative}) &&
                    original.SequenceEqual(File.ReadAllBytes(ini)),"Migrate to a relative path without changing position or INI");
                var disabled=File.ReadAllBytes(state);
                session.AutoPark=true;
                session.Save(state);
                session=WindowSession.Read(state);
                Check(session.AutoPark && !session.NativeMinimize && session.Position==new Point(-125,34) && session.LastIni==ini &&
                    File.ReadAllLines(state).SequenceEqual(new[]{"KeyWindow/1","-125","34",relative,"AutoPark=1"}),
                    "Automatic parking preserves the saved position and portable INI path");
                session.AutoPark=false;
                session.Save(state);
                Check(disabled.SequenceEqual(File.ReadAllBytes(state)) && !WindowSession.Read(state).AutoPark,
                    "Turning automatic parking off restores the original four-line state");

                Directory.Move(oldRoot,newRoot);
                state=Path.Combine(newRoot,"KeyWindow.state");
                ini=Path.Combine(newRoot,relative);
                Check(WindowSession.Read(state).LastIni==ini,"Resolve paths against the relocated state directory");
                using(var form=Launch(state))
                {
                    Check(form.Text==Path.GetFileNameWithoutExtension(ini) && form.ReadEditor().Start==Keys.F9,
                        "Reopen relocated Unicode profile with literal spaces, # and percent escapes");
                    form.Close();
                }
                Check(File.ReadAllLines(state)[3]==relative && original.SequenceEqual(File.ReadAllBytes(ini)),
                    "Closing after relocation preserves the portable path and profile");

                session.LastIni=Path.Combine(dir,"sibling","external.ini");
                session.Save(state);
                Check(File.ReadAllLines(state)[3]==@"..\sibling\external.ini" &&
                    WindowSession.Read(state).LastIni==session.LastIni,"Relative path to a sibling folder");
                session.LastIni=(state.StartsWith("Z:",StringComparison.OrdinalIgnoreCase) ? "Y:" : "Z:")+@"\other.ini";
                session.Save(state);
                Check(File.ReadAllLines(state)[3]==session.LastIni && WindowSession.Read(state).LastIni==session.LastIni,
                    "Keep an absolute path on another drive without accessing that drive");
                session.LastIni=null;
                session.Save(state);
                Check(File.ReadAllLines(state)[3]=="" && WindowSession.Read(state).LastIni==null,"Blank profile stays blank");
            }
            finally
            {
                File.Delete(state);
                File.Delete(ini);
                Directory.Delete(Path.GetDirectoryName(ini),false);
                RemoveLogs(Path.GetDirectoryName(state));
                Directory.Delete(Path.GetDirectoryName(state),false);
            }
        }
        static void MinimizeModes(string state)
        {
            var baseline=new[]{"KeyWindow/1","-123","50",""};
            foreach(bool automatic in new[]{false,true})
            foreach(bool native in new[]{false,true})
            {
                var session=new WindowSession{ Position=new Point(-123,50), AutoPark=automatic, NativeMinimize=native };
                session.Save(state);
                var expected=baseline.ToList();
                if(automatic)expected.Add("AutoPark=1");
                if(native)expected.Add("NativeMinimize=1");
                var saved=WindowSession.Read(state);
                Check(File.ReadAllLines(state).SequenceEqual(expected) && saved.Position==session.Position &&
                    saved.LastIni==null && saved.AutoPark==automatic && saved.NativeMinimize==native,
                    "Blank profile preserves independent options AutoPark="+automatic+" NativeMinimize="+native);
            }
            File.WriteAllLines(state,baseline.Concat(new[]{"NativeMinimize=1","AutoPark=1"}));
            var reversed=WindowSession.Read(state);
            Check(reversed.AutoPark && reversed.NativeMinimize,"Recognize both options in either order");
            foreach(var extra in new[]{
                new[]{"AutoPark=1","AutoPark=1"},new[]{"NativeMinimize=1","NativeMinimize=1"},
                new[]{"AutoPark=1","NativeMinimize=1","AutoPark=1"},new[]{"NativeMinimize=0"},
                new[]{"AutoPark=2"},new[]{"AutoPark=1","Unknown=1"},new[]{""}})
            {
                File.WriteAllLines(state,baseline.Concat(extra));
                try { WindowSession.Read(state); }
                catch(InvalidDataException) { continue; }
                throw new Exception("Unexpectedly accepted state options "+string.Join(",",extra));
            }
            Console.WriteLine("PASS Reject duplicate, invalid, extra or unknown state options");
        }
        [STAThread] public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Session-"+Guid.NewGuid().ToString("N"));
            string state=Path.Combine(dir,"KeyWindow.state");
            string first=Path.Combine(dir,"한글 프로필.버전=1.ini");
            string second=Path.Combine(dir,"다른 이름.버전=2.ini");
            Directory.CreateDirectory(dir);
            try { Test(state,first,second);PortablePaths(dir);MinimizeModes(state);return 0; }
            catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
            finally
            {
                foreach(string file in new[]{first,second,state})if(File.Exists(file))File.Delete(file);
                RemoveLogs(dir);
                Directory.Delete(dir,false);
            }
        }
    }
}
