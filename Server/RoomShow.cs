using Holdem;

namespace Holdem.Server;

internal sealed partial class Room
{
    // One disclosure per position and visit. Keep it outside both the hand snapshots
    // and the persistent ledger, including during reconnect and observer catch-up.
    readonly Dictionary<int, int> shown = new();

    bool CanShowNow(long now) => hand?.Settled == true && !betweenHands && paidAt > 0 &&
        now >= paidAt && now < paidAt + RoomProtocol.HoldMs;

    ShownCard[] ShownNow(Player only = null)
    {
        var cards = new List<ShownCard>();
        foreach (var owner in order)
        {
            if (owner.Left || (only != null && owner != only) ||
                !shown.TryGetValue(owner.Visit, out int mask)) continue;
            var seat = owner.Frames[^1].Seats[0];
            if ((mask & 1) != 0) cards.Add(new ShownCard { Visit = owner.Visit, Slot = 1, Card = seat.First });
            if ((mask & 2) != 0) cards.Add(new ShownCard { Visit = owner.Visit, Slot = 2, Card = seat.Second });
        }
        return cards.ToArray();
    }

    void ShowPocket(Player p, RoomCommand cmd, long now)
    {
        bool validId = cmd.Id is { Length: > 0 and <= 64 };
        void Reject(string reason) => p.Link?.Send(new RoomMessage {
            Type = "show-error", Message = reason, Code = Code, Hand = cmd.Hand,
            Revision = cmd.Revision, RequestId = validId ? cmd.Id : null
        });

        int index = Array.IndexOf(order, p);
        if (!validId || cmd.ShowMask is < 1 or > 3 || cmd.TargetVisit != p.Visit ||
            !CanShowNow(now) || cmd.Hand != number || cmd.Revision != revision ||
            (cmd.Code is { Length: > 0 } && cmd.Code != Code) ||
            index < 0 || p.Public || p.Left || p.Away || p.Link == null)
        {
            Reject("当前无法秀牌");
            return;
        }
        // A showdown (including an earlier all-in) already exposed every live hand.
        // Folded pockets and uncontested winners are deliberately still hidden.
        var face = publicFrame.Seats[index];
        if (face.First != Cards.Hidden || face.Second != Cards.Hidden)
        {
            Reject("手牌已经公开");
            return;
        }

        int before = shown.GetValueOrDefault(p.Visit);
        int after = before | cmd.ShowMask;
        if (before != after)
        {
            if (p.Requests.Contains(cmd.Id)) { Reject("请求已处理"); return; }
            RememberRequest(p, cmd.Id);
            shown[p.Visit] = after;
        }
        var publicCards = ShownNow(p);
        RoomMessage Event(string id) => new() {
            Type = "show", Code = Code, Hand = number, Revision = revision, SenderVisit = p.Visit,
            RequestId = id, Shown = publicCards
        };
        p.Link.Send(Event(cmd.Id));
        if (before == after) return;
        // Match the live-hand visibility rule used by Broadcast. Applicants
        // outside the room and players on a private waiting page get no event.
        var packet = Event(null);
        foreach (var viewer in Everyone)
            if (viewer != p && (Persistent || viewer.Public || order.Contains(viewer)))
                viewer.Link?.Send(packet);
    }
}
