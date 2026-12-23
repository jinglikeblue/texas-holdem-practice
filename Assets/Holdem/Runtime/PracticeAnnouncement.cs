using System;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // The notice is public text only. Keep the WebGL game socket free for a
    // lobby listing, a new invitation or the player's existing seat.
    public sealed partial class PracticeGame
    {
        string noticeEndpoint, publicMessage;
        double checkNoticeAt;
        UnityWebRequest noticeRequest;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        System.Threading.Tasks.Task<string> secureNotice;
#endif

        void ApplyNotice(string value)
        {
            if (value == null) return;
            string text = value.Trim();
            if (text.Length <= 100 && text != publicMessage && !(text.Length == 0 && publicMessage == null))
            {
                publicMessage = text;
                dirty = true;
            }
        }

        void StopNoticeRead()
        {
            noticeRequest?.Dispose();
            noticeRequest=null;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // Switching servers discards the old result, including a late success.
            secureNotice = null;
#endif
        }

        void PumpAnnouncement()
        {
            if (View!=null || room!=null || connecting || retrying || awaitingApproval ||
                menuPage==MenuPage.Solo || modal!=Window.None || ExitOverlay)
            {
                StopNoticeRead();
                return;
            }
            if (!RoomProtocol.ParseAddress(serverAddress, out var endpointUrl, out _) ||
                (Application.absoluteURL.StartsWith("https:",StringComparison.OrdinalIgnoreCase) &&
                 !endpointUrl.StartsWith("wss:",StringComparison.Ordinal))) return;
            if (noticeEndpoint!=endpointUrl)
            {
                StopNoticeRead();
                noticeEndpoint=endpointUrl;
                checkNoticeAt=Now+.75;
                if (!string.IsNullOrEmpty(publicMessage)) { publicMessage=""; dirty=true; }
            }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (secureNotice != null)
            {
                if (!secureNotice.IsCompleted) return;
                if (secureNotice.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
                    ApplyNotice(secureNotice.Result);
                secureNotice = null;
                return;
            }
#endif
            if (noticeRequest!=null)
            {
                if (!noticeRequest.isDone) return;
                if (noticeRequest.result==UnityWebRequest.Result.Success)
                    ApplyNotice(noticeRequest.downloadHandler.text);
                StopNoticeRead();
                return;
            }
            if (Now<checkNoticeAt) return;
            checkNoticeAt=Now+10;
            var uri=new Uri(endpointUrl);
            var http=new UriBuilder(uri.Scheme=="wss"?"https":"http",uri.Host,uri.Port,"/announcement");
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (uri.Scheme == "wss")
            {
                var target = http.Uri;
                secureNotice = System.Threading.Tasks.Task.Run(() => WindowsSecureTransport.ReadText(target));
                return;
            }
#endif
            noticeRequest=UnityWebRequest.Get(http.Uri);
            noticeRequest.timeout=5;
            noticeRequest.redirectLimit=0;
            noticeRequest.SendWebRequest();
        }

        void LobbyNotice(VisualElement parent, float y, float h)
        {
            float width=Mathf.Min(W-24,985), left=(W-width)/2;
            var bar=Tap(parent,"lobby-announcement","",left,y,width,h,1,()=>Open(Window.Announcement),"learn");
            var label=Left(bar,"公告    "+publicMessage.Replace('\n',' '),10,0,width-56,h-2,compact?12:14,Gold);
            label.style.overflow=Overflow.Hidden;
            label.style.textOverflow=TextOverflow.Ellipsis;
            Right(bar,"查看",width-48,0,38,h-2,12,Mint);
        }

        void AnnouncementPanel()
        {
            Dialog(534,340,"维护公告",Close);
            float w=pw-2*Pad;
            var text=Left(panel,publicMessage,Pad,TitleH+5,w,ph-TitleH-74,Font-2,White);
            text.style.whiteSpace=WhiteSpace.Normal;
            Tap(panel,"notice-ok","知道了",Pad,ph-60,w,46,Font,Close,"primary");
        }
    }
}
