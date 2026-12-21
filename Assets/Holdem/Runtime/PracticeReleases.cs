using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // Keep player-facing highlights in the build so the history works offline too.
        static readonly string[][] Releases = {
            new[] { "0.9.11",
                "局中打开邀请可直接观战，有空位自动申请。",
                "满座后空出位置或出局后，可点入座申请。",
                "房主同意后，下一次发牌自动入座。",
                "联机座位固定，本人头像与手牌整组居中。",
                "计时贴近头像，亮牌放大，本轮金额移到手牌上方。",
                "主池与边池分别堆放，点筹码可查争池玩家。",
                "点头像或亮牌就近选表情，派彩时也能发送。",
                "提前结束后，5 秒内可逐张预览未发公牌。" },
            new[] { "0.9.10",
                "单机和联机新增后台行动提醒。",
                "轮到你时，Windows 任务栏图标闪烁。",
                "网页版在标签标题显示「轮到你行动」。",
                "浏览器支持时，可在齿轮里允许桌面通知。",
                "切回游戏或本次行动结束，提醒自动停止。",
                "后台提醒默认开启，可在齿轮里单独关闭。" },
            new[] { "0.9.9",
                "本人头像固定在左下角，手牌居中。",
                "昵称、筹码和状态都放在头像圆内。",
                "点圆内文字不再弹出座位详情。",
                "行动用时置顶，光圈不再遮挡秒数。",
                "本轮投入合并到本人下注筹码。",
                "点金额可直接键入，回车填回总额。",
                "齿轮设置里统一调整防窥和声音。",
                "本手记录移到牌型图标下方。",
                "暂离时用点燃的烟标记回归按钮。",
                "强制暂离只保留等待区入口。",
                "等发牌和结算时也可点「我回来了」。" },
            new[] { "0.9.8",
                "联机点对手头像，可发四种表情。",
                "点昵称或筹码，查看座位详情。",
                "行动秒数移到当前玩家圆圈右上角。",
                "防窥等设置改为统一的滑动开关。",
                "房间名单对齐，移出按钮更醒目。" },
            new[] { "0.9.7",
                "暂离时自动弃牌，盲注照扣。",
                "行动超 1 分钟，房主可强制暂离。",
                "取消准备，两人在线即可开局。",
                "掉线不挡开局，房主可移出成员。",
                "出局后可留桌观战，不占座位。",
                "积分和带入明细可导出整张长图。",
                "累计时长只在积分顶部显示。",
                "行动金圈从 2 秒加快到 1 秒一次。",
                "掌声响起，中央和两侧撒出纸屑。",
                "筹码改为正俯视，叠放更清晰。",
                "自动记住上次成功入房的昵称。" },
            new[] { "0.9.6", "首页增加规则、教学和网页版链接。", "点击遮罩即可关闭积分和牌型面板。" },
            new[] { "0.9.5", "首页分为单机练习和联机对战。", "新增房间积分、明细和 CSV 导出。" },
            new[] { "0.9.4", "电脑启动后可分享网页版链接。", "邀请免口令，开局后需房主同意。" },
            new[] { "0.9.3", "新增新手引导、牌型图解与提示。", "中途加入可看到下一手入座提示。" },
            new[] { "0.9.2", "电脑端内置房间服务和网页版。" },
            new[] { "0.9.1", "联机默认盖牌，悬停或长按查看。", "开局前口令正确即可直接入房。" },
            new[] { "0.9.0", "联机支持 9 人、列表和中途申请。", "可以查看自己的弃牌。", "全下净赢或赢得大额筹码有掌声。" },
            new[] { "0.8.1", "全下后无人可再下注时先亮牌。" },
            new[] { "0.8.0", "开放单机练习、复盘和好友联机。", "使用四色牌，结算高亮最佳五张。" }
        };

        void ReleaseNotesPanel()
        {
            Dialog(748, 710, "版本日志", Close);
            float w = pw - 2 * Pad - 18, fs = portrait || compact ? 15 : 18;
            var scroll = Scroll(TitleH + 4, ph - TitleH - 18, w + 18, out var list);
            scroll.name = "release-scroll";
            float y = 4;
            foreach (var version in Releases)
            {
                bool current = version[0] == Application.version;
                if (y > 4) Box(list, 0, y, w, 1, Line);
                Left(list, "v" + version[0], 0, y, w * .55f, 43, fs + 3, current ? Gold : Mint, true);
                if (current) Right(list, "当前版本", w * .55f, y, w * .45f, 43, fs - 1, Gold, true);
                y += 44;
                for (int i = 1; i < version.Length; i++)
                {
                    float width = w - 18;
                    float units = 0;
                    foreach (char ch in version[i]) units += ch > 255 ? 1 : .62f;
                    float labelSize = Mathf.Min(fs, width / (units + .4f));
                    float height = fs * 1.5f + 8;
                    Box(list, 1, y + fs * .72f, 6, 6, current ? Gold : Mint, 3);
                    var entry = Left(list, version[i], 16, y, width, height, labelSize, White);
                    entry.style.unityTextAlign = TextAnchor.UpperLeft;
                    entry.style.whiteSpace = WhiteSpace.Normal;
                    y += height;
                }
                y += 12;
            }
            list.style.height = y;
        }
    }
}
