using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KeyWindow
{
    [DataContract]
    internal sealed class GitHubRelease
    {
        const string Repository="Extreme-Diablo/KeyWindow";
        const string Api="https://api.github.com/repos/"+Repository+"/releases/latest";
        internal static readonly Version Current=new Version(BuildVersion.Number);

        [DataMember(Name="tag_name",IsRequired=true)] string Tag { get; set; }
        [DataMember(Name="draft",IsRequired=true)] bool Draft { get; set; }
        [DataMember(Name="prerelease",IsRequired=true)] bool Prerelease { get; set; }

        internal static Version Read(byte[] json)
        {
            using(var input=new MemoryStream(json)){
                var release=(GitHubRelease)new DataContractJsonSerializer(typeof(GitHubRelease)).ReadObject(input);
                Version number;
                if(release==null || release.Draft || release.Prerelease || string.IsNullOrEmpty(release.Tag) ||
                    !Version.TryParse(release.Tag.Substring(1),out number) || number.Build<0 || number.Revision>=0 ||
                    release.Tag!="v"+number)throw new InvalidDataException("정식 릴리스 버전을 확인할 수 없습니다.");
                return number;
            }
        }

        internal static async Task<Version> Latest(CancellationToken token)
        {
            using(var client=new HttpClient(new HttpClientHandler{
                AllowAutoRedirect=false,UseCookies=false,SslProtocols=SslProtocols.Tls12
            })){
                client.Timeout=TimeSpan.FromSeconds(5);
                client.MaxResponseContentBufferSize=256*1024;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("KeyWindow/"+BuildVersion.Number);
                client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                using(var reply=await client.GetAsync(Api,token).ConfigureAwait(false)){
                    reply.EnsureSuccessStatusCode();
                    return Read(await reply.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
                }
            }
        }

        // Do not launch a URL supplied by the response.
        internal static string Page(Version number)
        {
            return "https://github.com/"+Repository+"/releases/tag/v"+number;
        }
    }

    internal sealed partial class MainForm
    {
        CancellationTokenSource updateCancel;
        Task<Version> updateQuery;
        Version pendingUpdate;
        bool updateManual;
        UpdateResultForm updateResult;
        internal Func<CancellationToken,Task<Version>> UpdateLookup { get; set; }

        internal void CheckForUpdates(bool manual)
        {
            if(Disposing || IsDisposed || busy || updateQuery!=null)return;
            if(pendingUpdate!=null){
                if(manual)updateManual=true;
                return;
            }
            try{
                updateManual=manual;
                updateCancel=new CancellationTokenSource();
                var token=updateCancel.Token;
                var fetch=UpdateLookup ?? GitHubRelease.Latest;
                string source=manual ? "수동" : "자동";
                updateQuery=Task.Run(async delegate{
                    try{
                        var latest=await fetch(token).ConfigureAwait(false);
                        if(token.IsCancellationRequested)return null;
                        if(latest==null)throw new InvalidDataException();
                        activity.Write("업데이트 확인",source+" · 현재 버전 "+GitHubRelease.Current+" · 최신 버전 "+latest);
                        return latest;
                    }catch(Exception e){
                        if(!token.IsCancellationRequested)UpdateFailure(source+" 조회",e);
                        return null;
                    }
                });
            }catch(Exception e){
                CancelUpdateCheck();
                UpdateFailure("조회 시작",e);
            }
        }

        void UpdateFailure(string step,Exception error)
        {
            var cause=error.GetBaseException();
            string detail=cause is OperationCanceledException || cause is TimeoutException ?
                "시간 초과" : cause.GetType().Name+" · "+cause.Message;
            activity.Write("업데이트 확인",step+" 실패 · "+detail);
        }

        void CancelUpdateCheck()
        {
            var cancel=updateCancel;
            updateCancel=null;
            updateQuery=null;
            pendingUpdate=null;
            if(cancel==null)return;
            try{using(cancel)cancel.Cancel();}
            catch(Exception e){UpdateFailure("조회 취소",e);}
        }

        // Consume the worker's result on the existing UI timer, even without a bound game.
        // No completion callback can open a window after the form has been closed.
        internal void PollUpdate(bool focused,Action<Version> present)
        {
            try{
                if(updateQuery!=null && updateQuery.IsCompleted){
                    var latest=updateQuery.GetAwaiter().GetResult();
                    updateQuery=null;
                    updateCancel.Dispose();
                    updateCancel=null;
                    if(latest!=null && (updateManual || latest>GitHubRelease.Current))pendingUpdate=latest;
                }
                if(pendingUpdate==null || Returning || busy || choosingTime || !Enabled ||
                    (!updateManual && (Active || !focused)) || (trayMenu!=null && trayMenu.Visible) || recentMenu.Visible)return;
                var key=ActiveControl as KeyField;
                var choice=ActiveControl as ComboBox;
                if(!updateManual && ((key!=null && key.Armed) || (choice!=null && choice.DroppedDown)))return;
                var version=pendingUpdate;
                pendingUpdate=null;
                present(version);
            }catch(Exception e){
                CancelUpdateCheck();
                UpdateFailure("결과 표시",e);
            }
        }

        internal void ShowUpdate(Version latest)
        {
            if(Disposing || IsDisposed)return;
            CloseUpdateResult();
            var view=new UpdateResultForm(latest,page=>{
                try{Task.Run(()=>OpenRelease(page,LaunchBrowser));}
                catch(Exception e){UpdateFailure("브라우저 열기",e);}
            });
            updateResult=view;
            view.FormClosed+=delegate{if(updateResult==view)updateResult=null;};
            // An owned form is hidden when its owner is minimized. Keep the
            // helper where it is and let the regular input timer keep running.
            try{view.Show();}
            catch{CloseUpdateResult();throw;}
        }

        void CloseUpdateResult()
        {
            var view=updateResult;
            updateResult=null;
            if(view==null)return;
            try{view.Dispose();}
            catch(Exception e){UpdateFailure("결과창 닫기",e);}
        }

        static void LaunchBrowser(string page)
        {
            var process=Process.Start(new ProcessStartInfo(page){UseShellExecute=true});
            if(process!=null)process.Dispose();
        }

        internal void OpenRelease(string page,Action<string> open)
        {
            try{open(page);}
            catch(Exception e){UpdateFailure("브라우저 열기",e);}
        }

    }

    internal sealed class UpdateResultForm : Surface
    {
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get{
                var p=base.CreateParams;
                p.ExStyle|=0x08000000; // WS_EX_NOACTIVATE
                return p;
            }
        }

        internal UpdateResultForm(Version latest,Action<string> open)
        {
            bool available=latest>GitHubRelease.Current;
            Text="KeyWindow 업데이트 확인";
            ShowInTaskbar=false;
            MinimizeBox=false;
            FitScreen(380,available ? 194 : 158);
            PositionNearTray();
            Caption(this,available ? "새 버전이 있습니다." : "새로운 정식 버전이 없습니다.",
                18,12,344,29,Accent,17,true);
            Caption(this,"현재 버전",18,49,124,23,Muted);
            Caption(this,GitHubRelease.Current.ToString(),152,49,210,23,Ink,14,true);
            Caption(this,"최신 버전",18,74,124,23,Muted);
            Caption(this,latest.ToString(),152,74,210,23,available ? Accent : Ink,14,true);
            int y=available ? 144 : 108;
            if(available){
                Caption(this,"다운로드 페이지를 여시겠습니까?",18,105,344,25,Ink);
                var yes=ActionButton(this,"예",192,y,80,32,delegate{
                    Close();
                    open(GitHubRelease.Page(latest));
                });
                yes.SetColors(Primary,OnColor);
            }
            CancelButton=ActionButton(this,available ? "아니요" : "닫기",282,y,80,32,delegate{Close();});
        }
    }
}
