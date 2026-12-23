using Holdem;
using Holdem.Server;

// Use a separate directory per run. Never read or modify the live rankings.
static class ProfitChecks
{
    public static void Run()
    {
        string folder = Path.Combine(Path.GetTempPath(), "HoldemProfitChecks-" + Guid.NewGuid().ToString("N"));
        var book = new ProfitBook(folder);
        void Check(bool valid, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            if (!valid) throw new Exception("Profit ledger regression at line " + line);
        }
        void Restart() { book.Dispose(); book = new ProfitBook(folder); }
        void Deal(string id, string player, int delta, long time, string rival = "Dealer")
        {
            // Refund and original stake must cancel, including split-pot awards.
            var frame = new TableView {
                Roster = new[] { player, rival }, Settled = true,
                Seats = new[] { new Seat { Paid = 550, Award = 500 + delta, Refund = 50 },
                    new Seat { Paid = 500, Award = 500 - delta } }
            };
            book.Record(id, frame, time);
        }
        long Score(string name) => book.Top().Single(s => s.Nick == name).Profit;
        Check(book.Top().Length == 0);
        Deal("a1", "飞鱼", 150, 1);
        Deal("a2", "飞鱼", -60, 2);
        Deal("a2", "飞鱼", -60, 2);
        Check(Score("飞鱼") == 90);
        Restart();
        Check(Score("飞鱼") == 90 && book.Top().Length == 1);
        Deal("b1", "飞鱼", 30, 3);
        Deal("b2", "alex", 300, 4);
        Deal("b3", "Alex", 300, 5);
        Deal("b4", "alex", 0, 6);
        Deal("b5", "Sam", 120, 7);
        Deal("b6", "Ben", 120, 7);
        Deal("b7", "小林A", -60, 7);
        Deal("b8", "小林a", 0, 7);
        Restart();
        Deal("b1", "飞鱼", 30, 8);
        Check(Score("飞鱼") == 120);
        Check(book.Top().Select(p => p.Nick).SequenceEqual(new[] { "alex", "Alex", "飞鱼", "Ben", "Sam" }));
        Deal("b9", "小林A", 70, 9);
        Deal("b10", "小林a", 60, 9);
        Check(Score("小林A") == 10 && Score("小林a") == 60);
        Deal("twins", "飞鱼", 550, 12, "飞鱼");
        Restart();
        Check(Score("飞鱼") == 120);
        Deal("b11", "WWWWWaaWWWWW", 3, 10);
        Deal("b12", "WWWWWbbWWWWW", 4, 11);
        Check(Score("WWWWWaaWWWWW") == 3 && Score("WWWWWbbWWWWW") == 4);
        for (int i = 0; i < 101; i++)
            Deal("table" + i, "榜" + (char)(0x4e00 + i), 410, i + 12);
        var top = book.Top();
        string last = "榜" + (char)(0x4e00 + 100);
        Check(top.Length == 100 && !top.Any(r => r.Nick == last));
        Deal("another", last, 1, 150);
        Check(book.Top().Length == 100 && book.Top()[0].Nick == last && Score(last) == 411);
        string data = Path.Combine(folder, "profits.jsonl");
        var bytes = File.ReadAllBytes(data);
        using (var other = new ProfitBook(folder))
            Check(!other.Ready);
        Check(book.Ready);
        // Reject, don't truncate, damaged data. Fail closed for same-length replacement too.
        File.AppendAllText(data, "{\"Hand\":");
        Restart();
        Check(!book.Ready && new FileInfo(data).Length > bytes.Length);
        File.WriteAllBytes(data, bytes);
        Restart();
        Check(Score(last) == 411);
        File.Move(data, data + ".original");
        File.WriteAllBytes(data, bytes);
        if (OperatingSystem.IsWindows()) Check(!book.ProtectExit(out _));
        File.Delete(data);
        File.Move(data + ".original", data);
        using (var blocked = new FileStream(data, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Deal("retry", last, 10, 151);
            Deal("retry", last, 10, 151);
            Check(book.Top() == null);
        }
        // Simulate a process restart before the failed append can be retried.
        var pending = Path.Combine(folder, "pending.json");
        byte[] replay = File.ReadAllBytes(pending);
        Restart();
        Check(!File.Exists(pending));
        Check(Score(last) == 421);
        // A process exit after the journal flush but before outbox removal
        // must not apply the already committed result again.
        File.WriteAllBytes(pending, replay);
        Restart();
        Check(Score(last) == 421 && !File.Exists(pending));
        Check(book.ProtectExit(out _));
        void RemoveFixture()
        {
            if (Path.GetDirectoryName(folder) != Path.TrimEndingDirectorySeparator(Path.GetTempPath()) ||
                !Path.GetFileName(folder).StartsWith("HoldemProfitChecks-", StringComparison.Ordinal) ||
                File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) throw new IOException(folder);
            Directory.Delete(folder, true);
        }
        book.Dispose();
        RemoveFixture();
        Console.WriteLine("PASS rankings: net, legacy restart, replacement, pending writes, exclusive writer and top 100");
    }
}
