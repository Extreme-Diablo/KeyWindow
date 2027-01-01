using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace KeyWindow
{
    internal static class ReturnKeyDialogTests
    {
        const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;

        static void Check(bool ok,string description)
        {
            if(!ok)throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static void Click(IButtonControl button)
        {
            // PerformClick requires a visible parent. Exercise the handler without showing the dialog.
            typeof(Button).GetMethod("OnClick",Private).Invoke(button,new object[]{EventArgs.Empty});
        }
        static void SavePreview(ReturnKeyDialog dialog)
        {
            typeof(Control).GetMethod("CreateControl",Private,null,new[]{typeof(bool)},null)
                .Invoke(dialog,new object[]{true});
            dialog.PerformLayout();
            using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){
                dialog.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"return-key.png"));
            }
        }
        static void TestDialog()
        {
            using(var d=new ReturnKeyDialog(Keys.T,true,k=>k==Keys.T)){
                var key=d.Controls.OfType<KeyField>().Single();
                var send=d.Controls.OfType<OptionCheck>().Single();
                var ok=(Button)d.AcceptButton;
                Check(!d.Visible && send.Checked && key.Enabled && key.Value==Keys.T && ok.Enabled,
                    "Return key defaults to T and can match the ordinary stop key");
                Check(d.Controls.Cast<Control>().Any(c=>c.Text.Contains("종료 키에서")),
                    "The return dialog warns when the chosen key would stop input");
                key.Value=Keys.None;
                Check(!ok.Enabled,"An empty key cannot be accepted while sending is enabled");
                key.Value=Keys.LButton;
                Check(ok.Enabled,"A mouse button can be saved as the return key");
                Check(d.Controls.Cast<Control>().Any(c=>c.Text.Contains("마을 도착까지")),
                    "The return dialog updates protection guidance for a non-stop key");
                key.Value=Keys.Control|Keys.R;
                Check(!ok.Enabled,"A key combination cannot be saved as the return key");
                var msg=Message.Create(key.Handle,0x100,new IntPtr((int)Keys.F9),new IntPtr(1));
                key.PreProcessMessage(ref msg);
                Check(key.Value==(Keys.Control|Keys.R) && !ok.Enabled,
                    "An unarmed return field ignores a function key");
                typeof(KeyField).GetMethod("OnMouseDown",Private).Invoke(key,
                    new object[]{new MouseEventArgs(MouseButtons.Left,1,5,5,0)});
                Check(key.PreProcessMessage(ref msg) && key.Value==Keys.F9 && ok.Enabled,
                    "A single function key can be captured after clicking the return key field");
                Click(ok);
                Check(d.DialogResult==DialogResult.OK && d.SelectedKey==Keys.F9,"Confirm applies the selected key");
            }
            using(var d=new ReturnKeyDialog(Keys.F8)){
                var key=d.Controls.OfType<KeyField>().Single();
                var send=d.Controls.OfType<OptionCheck>().Single();
                send.Checked=false;
                Check(!key.Enabled && ((Button)d.AcceptButton).Enabled,"Turning off return keeps stop-only scheduling available");
                send.Checked=true;
                Check(key.Enabled && key.Value==Keys.F8,"Toggling the checkbox preserves the current edit");
                Click(d.Controls.OfType<ActionControl>().Single(b=>b.Text=="기본값 T"));
                Check(key.Value==Keys.T,"Reset restores T");
                Click(d.CancelButton);
                Check(d.DialogResult==DialogResult.Cancel && d.SelectedKey==Keys.F8,"Cancel discards edits");
            }
            using(var d=new ReturnKeyDialog(Keys.None)){
                var send=d.Controls.OfType<OptionCheck>().Single();
                Check(!send.Checked && !d.Controls.OfType<KeyField>().Single().Enabled,
                    "An explicitly disabled return setting opens unchecked");
                send.Checked=true;
                Click(d.AcceptButton);
                Check(d.SelectedKey==Keys.T,"Re-enabling a disabled return setting suggests T");
            }
            using(var d=new ReturnKeyDialog(Keys.T)){
                SavePreview(d);
                d.Controls.OfType<OptionCheck>().Single().Checked=false;
                Click(d.AcceptButton);
                Check(d.DialogResult==DialogResult.OK && d.SelectedKey==Keys.None,"Confirm can disable the return key");
            }
        }
        [STAThread] public static int Main()
        {
            try{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                TestDialog();
                return 0;
            }catch(Exception e){Console.Error.WriteLine("FAIL "+e);return 1;}
        }
    }
}
