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
        static ContextMenuStrip RecentMenu(MainForm form)
        {
            typeof(MainForm).GetMethod("BuildRecentMenu",Private).Invoke(form,null);
            return Field<ContextMenuStrip>(form,"recentMenu");
        }
        static string[] RecentPaths(MainForm form)
        {
            return RecentMenu(form).Items.Cast<ToolStripItem>().Where(i=>i.Tag is string)
                .Select(i=>(string)i.Tag).ToArray();
        }
        static void TestRecentFiles(string dir)
        {
            string state=Path.Combine(dir,"recent.state");
            string sub=Path.Combine(dir,"history");
            Directory.CreateDirectory(sub);
            var files=Enumerable.Range(0,10).Select(i=>Path.Combine(sub,"설정 & "+i+".ini")).ToArray();
            string twin=Path.Combine(dir,Path.GetFileName(files[9]));
            try{
                using(var form=Launch(state)){
                    Check(RecentPaths(form).Length==0,"Empty recent menu contains no files");
                    foreach(var file in files)form.WriteFile(file);
                    Check(RecentPaths(form).SequenceEqual(files.Reverse().Take(8)),
                        "Only the eight most recently saved INIs are listed, newest first");
                    form.WriteFile(twin);
                    var menu=RecentMenu(form);
                    Check(menu.Items[0].Text!=menu.Items[1].Text && menu.Items[0].ToolTipText==twin &&
                        menu.Items[1].ToolTipText==files[9],"Same-name recent profiles show their folders and full paths");
                    menu.Items[3].PerformClick();
                    Check(Field<string>(form,"path")==files[7] && RecentPaths(form).Take(3).SequenceEqual(new[]{files[7],twin,files[9]}),
                        "A recent-menu click opens the selected file and promotes it once");
                    form.WriteFile(files[7].ToUpperInvariant());
                    Check(RecentPaths(form).Length==8 && RecentPaths(form)[1]==twin,
                        "Case-only changes do not duplicate history");
                    form.WriteFile(files[7]);
                    form.Close();
                }
                var saved=WindowSession.Read(state);
                Check(saved.LastIni==files[7] && saved.RecentFiles.Count==8 && saved.RecentFiles[1]==twin &&
                    File.ReadAllLines(state).Contains(@"Recent=history\설정 & 7.ini"),"Recent paths are portable and distinct from the last INI");
                using(var form=Launch(state)){
                    Check(RecentPaths(form).SequenceEqual(saved.RecentFiles),"Recent order survives a normal restart");
                    string active=Field<string>(form,"path");
                    File.Delete(twin);
                    RecentMenu(form).Items[1].PerformClick();
                    Check(RecentPaths(form).Length==7 && !RecentPaths(form).Contains(twin) && Field<string>(form,"path")==active,
                        "A missing recent file leaves the editor intact and drops only that entry");
                    File.WriteAllText(files[9],"invalid");
                    RecentMenu(form).Items[1].PerformClick();
                    Check(Field<string>(form,"path")==active && RecentPaths(form)[0]==active,
                        "A damaged INI cannot replace the open file or jump to the top");
                    var menu=RecentMenu(form);
                    menu.Items[menu.Items.Count-1].PerformClick();
                    Check(RecentPaths(form).Length==0 && File.Exists(files[7]) && File.Exists(files[9]),
                        "Clearing recent history does not delete INIs");
                    form.Close();
                }
                using(var form=Launch(state)){
                    Check(Field<string>(form,"path")==files[7] && RecentPaths(form).Length==0,
                        "Cleared history stays empty while the last profile still reopens");
                    form.Close();
                }
            }
            finally{
                foreach(string file in files)File.Delete(file);
                File.Delete(twin);
                File.Delete(state);
                Directory.Delete(sub,false);
            }
        }
        static void TestLegacySave(string dir)
        {
            string state=Path.Combine(dir,"import.state");
            string file=Path.Combine(dir,"기존 설정.ini");
            string backups=Path.GetFileName(file)+"*.bak";
            try{
                File.WriteAllText(file,"[SETTING]\r\nWindow=디아블로 IV\r\nKeyStart=VK_F8\r\nKeyStop01=VK_F2\r\n"+
                    "KeySkillBoost1=VK_LBUTTON\r\nCheckStartBoost1=1\r\nUseRandom=0\r\n",System.Text.Encoding.Unicode);
                byte[] original=File.ReadAllBytes(file);
                using(var form=Launch(state)){
                    form.Display(Profile.Read(file),file);
                    Field<CheckBox>(form,"random").Checked=true;
                    Field<CheckBox>(form,"random").Checked=false;
                    Check(!Field<bool>(form,"dirty") && !File.Exists(file+".bak") && original.SequenceEqual(File.ReadAllBytes(file)),
                        "Undoing an INPUT edit compares supported settings without converting the original");
                    Field<CheckBox>(form,"random").Checked=true;
                    Check(Field<bool>(form,"dirty") && original.SequenceEqual(File.ReadAllBytes(file)) &&
                        !File.Exists(file+".bak"),"Editing an imported profile leaves the source untouched until Save");
                    form.WriteFile(file);
                    Check(form.Text=="기존 설정" && !Field<bool>(form,"dirty") && Field<string>(form,"path")==file &&
                        original.SequenceEqual(File.ReadAllBytes(file+".bak")) && File.ReadAllLines(file).Contains("FormatVersion=2"),
                        "Saving at the original path converts the INI with a byte-identical backup and keeps the title");
                    form.Close();
                }
                var session=WindowSession.Read(state);
                Check(session.LastIni==file && session.RecentFiles.SequenceEqual(new[]{file}),
                    "Only the converted INI appears in the last and recent paths");
                using(var form=Launch(state)){
                    var p=form.ReadEditor();
                    Check(!p.IsLegacy && p.Start==Keys.F8 && p.RandomEnabled && RecentPaths(form).Single()==file,
                        "Restart restores the native profile and the edit made before conversion");
                    Field<CheckBox>(form,"random").Checked=false;
                    form.WriteFile(file);
                    Check(!Profile.Read(file).RandomEnabled && original.SequenceEqual(File.ReadAllBytes(file+".bak")) &&
                        Directory.GetFiles(dir,backups).Length==1,"Later edits save normally and keep only the original backup");
                    form.Close();
                }
            }
            finally{
                File.Delete(state);
                File.Delete(file);
                foreach(string backup in Directory.GetFiles(dir,backups))File.Delete(backup);
            }
        }
        static bool EmptyFileLoaded(MainForm f)
        {
            var p=f.ReadEditor();
            return f.Text=="새 파일" && Field<string>(f,"path")==null && !Field<bool>(f,"dirty") &&
                p.Start==Keys.F1 && p.ExtraStarts.Count==0 && p.Stops.SequenceEqual(new[]{Keys.F2}) &&
                p.Pauses.Count==0 && p.Rules.Count==0 && p.DisabledRules.Count==0 && p.Sequences.Count==0 &&
                Field<Target>(f,"target")==null && !Field<Button>(f,"run").Enabled;
        }
        static void Test(string state,string first,string second,string example)
        {
            using(var form=Launch(null))
                Check(EmptyFileLoaded(form),"A form without a state path always starts with a new file");
            var profile=TestProfiles.WithRules();
            profile.Start=Keys.F8;
            profile.Save(first);
            byte[] original=File.ReadAllBytes(first);
            Point expected;
            using(var receiver=new ReceiverForm())
            using(var form=Launch(state))
            {
                Check(EmptyFileLoaded(form) && !File.Exists(example),
                    "An installation without the example starts empty even when another INI exists");
                Field<CheckBox>(form,"autoPark").Checked=true;
                Field<Choice>(form,"parkMode").SelectedIndex=1;
                Field<Choice>(form,"style").SelectedIndex=(int)AppStyle.Light;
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
            // Leave a valid example available throughout restoration, including
            // the missing and invalid last-file cases. Do not substitute its keys.
            Directory.CreateDirectory(Path.GetDirectoryName(example));
            File.Copy(first,example);
            using(var form=Launch(state))
            {
                Check(Near(form.Location,expected),"Restore the closed window location");
                Check(Field<CheckBox>(form,"autoPark").Checked && Field<Choice>(form,"parkMode").SelectedIndex==1,
                    "Restore the automatic minimization checkbox and selected method together");
                Check(Field<Choice>(form,"style").SelectedIndex==(int)AppStyle.Light && !Surface.Dark,
                    "Restoring the last INI also restores the separately selected light style");
                Check(form.Text==Path.GetFileNameWithoutExtension(first) && form.ReadEditor().Start==Keys.F8,
                    "Restore Unicode INI path with dots, spaces and equals sign");
                Check(Field<Target>(form,"target")==null && Field<Engine>(form,"engine")==null &&
                    !Field<Button>(form,"run").Enabled,"Never restore a target or start a run");
                var before=File.ReadAllBytes(state);
                form.WriteFile(second);
                Field<Choice>(form,"style").SelectedIndex=(int)AppStyle.Dark;
                FormClosingEventHandler cancel=delegate(object sender,FormClosingEventArgs e){e.Cancel=true;};
                form.FormClosing+=cancel;
                form.Close();
                form.FormClosing-=cancel;
                Check(!form.IsDisposed && before.SequenceEqual(File.ReadAllBytes(state)),
                    "Cancelled close does not commit session state");
                form.Close();
            }
            Check(WindowSession.Read(state).Style==AppStyle.Dark,"Save a new style after a cancelled close is retried");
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
                Check(EmptyFileLoaded(form) && !File.Exists(second),
                    "A missing last INI stays missing and does not activate the example");
                form.Display(Profile.Read(first),first);
                form.Close();
            }
            File.WriteAllText(first,"[SETTING]\r\nKeyStart=bad-key");
            using(var form=Launch(state))
            {
                Check(EmptyFileLoaded(form),"An invalid last INI starts empty even when the example is available");
                form.Close();
            }
            File.WriteAllText(state,"invalid session data");
            using(var form=Launch(state))
            {
                Check(EmptyFileLoaded(form),"Corrupt session data opens a new file without applying the example");
                form.Close();
            }
            Check(original.SequenceEqual(File.ReadAllBytes(example)),"Restoring other profiles preserves the example");
            string old=Path.Combine(Path.GetDirectoryName(example),"연속키 예제.ini");
            string unrelated=Path.Combine(Path.GetDirectoryName(state),"연속키 예제.ini");
            var saved=new WindowSession{LastIni=old,RecentFiles=new System.Collections.Generic.List<string>{old,example,unrelated}};
            saved.Save(state);
            var migrated=WindowSession.Read(state);
            Check(migrated.LastIni==example && migrated.RecentFiles.SequenceEqual(new[]{example,unrelated}),
                "Only a missing packaged example migrates to the new name and history stays unique");
            using(var form=Launch(state)){
                Check(form.Text=="연속키예제" && form.ReadEditor().Start==Keys.F8,"Restore a renamed packaged example");
                form.Close();
            }
            File.Copy(example,old);
            try{
                saved.Save(state);
                Check(WindowSession.Read(state).LastIni==old,"An existing file with the old name remains selected");
            }finally{File.Delete(old);}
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
                var profile=TestProfiles.WithRules();
                profile.Start=Keys.F9;
                profile.Save(ini);
                var original=File.ReadAllBytes(ini);
                File.WriteAllLines(state,new[]{"KeyWindow/1","-125","34",ini});
                var session=WindowSession.Read(state);
                Check(session.LastIni==ini,"Read legacy absolute INI path");
                Check(session.Style==AppStyle.System,"Legacy sessions follow the Windows app style");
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
        static void SessionOptions(string state)
        {
            var baseline=new[]{"KeyWindow/1","-123","50",""};
            foreach(bool automatic in new[]{false,true})
            foreach(bool native in new[]{false,true})
            foreach(var style in new[]{AppStyle.System,AppStyle.Light,AppStyle.Dark})
            {
                var session=new WindowSession{ Position=new Point(-123,50), AutoPark=automatic, NativeMinimize=native, Style=style };
                session.Save(state);
                var expected=baseline.ToList();
                if(automatic)expected.Add("AutoPark=1");
                if(native)expected.Add("NativeMinimize=1");
                if(style!=AppStyle.System)expected.Add("Style="+style);
                var saved=WindowSession.Read(state);
                Check(File.ReadAllLines(state).SequenceEqual(expected) && saved.Style==style && saved.Position==session.Position &&
                    saved.LastIni==null && saved.AutoPark==automatic && saved.NativeMinimize==native,
                    "Blank profile preserves independent options AutoPark="+automatic+" NativeMinimize="+native+" Style="+style);
            }
            File.WriteAllLines(state,baseline.Concat(new[]{"Style=System","NativeMinimize=1","AutoPark=1"}));
            var reversed=WindowSession.Read(state);
            Check(reversed.AutoPark && reversed.NativeMinimize && reversed.Style==AppStyle.System,
                "Recognize an explicit system style and both flags in reverse order");
            Check(reversed.ReturnKey==Keys.T,"Existing state files default to T for a scheduled town return");
            foreach(Keys key in new[]{Keys.None,Keys.F8,Keys.T,Keys.D3,Keys.RControlKey,Keys.OemQuestion,Keys.LButton,Keys.XButton2}){
                reversed.ReturnKey=key;
                reversed.Save(state);
                Check(WindowSession.Read(state).ReturnKey==key,"Remember scheduled return key "+key);
            }
            foreach(var extra in new[]{
                new[]{"ReturnKey=T","ReturnKey=Off"},new[]{"ReturnKey="},new[]{"ReturnKey=VK_XBUTTON3"},
                new[]{"Style=System","Style=Light"},new[]{"Style=Dark","Style=Dark"},new[]{"Style="},
                new[]{"Style=1"},new[]{"Style=Unknown"},new[]{"AutoPark=1","NativeMinimize=1","Style=Dark","Style=System"},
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
            string example=Path.Combine(dir,"ini","연속키예제.ini");
            Directory.CreateDirectory(dir);
            try { TestRecentFiles(dir);TestLegacySave(dir);Test(state,first,second,example);PortablePaths(dir);SessionOptions(state);return 0; }
            catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
            finally
            {
                foreach(string file in new[]{first,second,state,example})if(File.Exists(file))File.Delete(file);
                if(Directory.Exists(Path.GetDirectoryName(example)))Directory.Delete(Path.GetDirectoryName(example),false);
                RemoveLogs(dir);
                Directory.Delete(dir,false);
            }
        }
    }
}
