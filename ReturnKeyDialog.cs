using System.Windows.Forms;

namespace KeyWindow
{
    internal sealed class ReturnKeyDialog : TrayEditor
    {
        internal Keys SelectedKey { get; private set; }

        internal ReturnKeyDialog(Keys current,bool verifyReturn=true)
        {
            Text="예약 중지 · 마을 귀환";
            ShowInTaskbar=false;
            MinimizeBox=false;
            StartPosition=FormStartPosition.CenterParent;
            FitScreen(356,222);

            SelectedKey=current;
            var send=new OptionCheck{Text="예약 중지 시 마을 귀환 키 보내기",
                Checked=current!=Keys.None,Bounds=Box(16,10,324,30)};
            Controls.Add(send);
            Caption(this,"귀환 키",16,47,62,30,Ink,14,true);
            var key=new KeyField(this,"마을 귀환 키",84,47,144,30);
            key.Value=send.Checked ? current : Keys.T;
            var reset=ActionButton(this,"기본값 T",236,47,104,30,delegate{key.Value=Keys.T;});
            var hint=Caption(this,"",16,84,324,23,Muted,13);
            var action=Caption(this,"",16,109,324,23,Ink,13);
            var warning=Caption(this,"화면 인식 설정 · 마을 도착 확인 "+(verifyReturn ? "켜짐" : "꺼짐"),
                16,132,324,23,verifyReturn ? Muted : Amber,13);

            var ok=ActionButton(this,"확인",164,170,84,36,delegate{
                if(send.Checked && !Profile.IsSupported(key.Value))return;
                SelectedKey=send.Checked ? key.Value : Keys.None;
                Finish(DialogResult.OK);
            });
            ok.SetColors(Primary,OnColor);
            AcceptButton=ok;
            CancelButton=ActionButton(this,"취소",256,170,84,36,delegate{Finish(DialogResult.Cancel);});

            System.EventHandler update=delegate{
                bool valid=Profile.IsSupported(key.Value);
                key.Enabled=reset.Enabled=warning.Visible=send.Checked;
                ok.Enabled=!send.Checked || valid;
                hint.Text=!send.Checked ? "" : valid ? "키 칸을 클릭하고 게임의 귀환 키를 누르세요." :
                    "귀환 키를 지정하거나 위 체크를 해제하세요.";
                hint.SetTone(valid ? Muted : Amber);
                action.Text=send.Checked ? "반복과 연속 키를 멈춘 뒤 귀환 키를 한 번 보냅니다." :
                    "예약 시간이 되면 헬퍼 입력만 멈춥니다.";
            };
            send.CheckedChanged+=update;
            key.Edited+=update;
            update(this,System.EventArgs.Empty);
        }
    }
}
