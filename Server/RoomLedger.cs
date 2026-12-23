using Holdem;

namespace Holdem.Server;

// The hub serializes all mutations. Retain only accounting data for closed stacks,
// not player objects, resume keys or the private hand frames they contained.
internal sealed class RoomLedger
{
    readonly List<RoomBuyIn> entries = new();
    public void Restore(IEnumerable<RoomBuyIn> saved) => entries.AddRange(saved);
    public int Original(Player player) => open.TryGetValue(player, out int i) ? entries[i].Amount : 0;
    readonly Dictionary<Player, int> open = new();

    public void Begin(Player player, int hand, bool late)
    {
        // A continuing player carries a stack forward. Waiting or reconnecting
        // never credits a fresh stack and a recycled seat is a different Player.
        if (open.ContainsKey(player)) return;
        open.Add(player, entries.Count);
        entries.Add(new RoomBuyIn {
            Nick = player.Name, Owner = player.Owner, Visit = player.Visit, Seat = player.Id, FirstHand = hand, LastHand = hand,
            Amount = player.Stack, Balance = player.Stack, Late = late,
            StartedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
    }

    public void Update(Player player, int hand, Seat seat, bool settled)
    {
        int index = open[player];
        var row = entries[index];
        row.LastHand = hand;
        if (player.Left && player.Owner != 0)
        {
            // The opening stack was already cashed out on departure. Replace
            // that value with the final balance including any uncalled refund.
            row.CashOut = seat.Chips;
            row.Balance = 0;
        }
        else row.Balance = seat.Chips;
        // Paid includes all streets, including blinds and folded contributions.
        // Keep the stake neutral until settlement has applied every award and refund.
        row.Pending = settled ? 0 : seat.Paid;
        if (settled) row.Hands++;
        entries[index] = row;
        if (settled && (player.Left || seat.Chips == 0))
            Finish(player, player.Left ? player.ExitReason : BuyInStatus.Eliminated);
    }

    // Keep the original visit open for pending contributions and delayed awards.
    public void Depart(Player player)
    {
        if (!open.TryGetValue(player, out int index)) return;
        var row = entries[index];
        row.CashOut = row.Balance;
        row.Balance = 0;
        row.ClosedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        entries[index] = row;
    }

    public void Finish(Player player, BuyInStatus reason)
    {
        if (!open.Remove(player, out int index)) return;
        var row = entries[index];
        row.CashOut += row.Balance;
        row.Balance = 0;
        if (row.ClosedAt == 0) row.ClosedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        row.Status = reason;
        entries[index] = row;
    }

    public RoomBuyIn[] Snapshot()
    {
        // Copy value types before handing them to the asynchronous socket writer.
        var rows = entries.ToArray();
        foreach (var (player, index) in open)
            rows[index].Status = player.Left ? BuyInStatus.Departing :
                player.Link == null ? BuyInStatus.Offline : BuyInStatus.Playing;
        return rows;
    }
}
