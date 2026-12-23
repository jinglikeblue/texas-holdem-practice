using System.Diagnostics;
using System.Text.Json;
using Holdem.Server;
using Holdem;
using static Holdem.Server.SharedBoard;

// All scores, DB files, old journals and worker processes here are disposable.
// Each worker opens a distinct service instance and its own durable outbox.
static class BoardChecks
{
    static string Id() => Guid.NewGuid().ToString("N");
    static void Check(bool pass, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!pass) throw new InvalidOperationException("Board check at line " + line);
    }
    static void Reject(Action action)
    {
        try { action(); }
        catch (Exception e) when (BoardFiles.Error(e)) { return; }
        throw new Exception("Expected refusal");
    }
    static LocalStatus State(SharedBoard board)
    {
        var result = new LocalStatus();
        board.Describe(result, "ours");
        return result;
    }
    static LocalRequest Request(LocalStatus info, bool merge = false) => new() {
        Id = Id(), Op = merge ? "merge" : "clearShared", Epoch = info.Epoch, Board = info.Board,
        Confirmation = merge ? info.Exclusions ? "确认排除并合并" : "确认合并" : "清空共享榜", Claim = "ours",
        Sources = info.Sources, Content = info.Content, Members = info.Members
    };
    static Deal Score(LocalStatus info, long amount, long time = 1, string name = "飞鱼") =>
        new(info.Board, info.Epoch, Id(), time, [new Delta(name, amount), new Delta("Dealer", -amount)]);

    public static void Worker(string[] args)
    {
        int port = int.Parse(args[2]), amount = int.Parse(args[3]);
        string root = args[1];
        using var db = new SharedBoard(port, Path.Combine(root, "worker-" + port), Path.Combine(root, "board"));
        var state = State(db);
        for (int i = 1; i <= 100; i++)
        {
            var deal = Score(state, amount, i + 100);
            db.Enqueue(deal);
            db.Enqueue(deal);
            Check(db.Healthy);
        }
    }

    public static async Task Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "HoldemBoard-" + Id());
        string path = Path.Combine(root, "board");
        string restorePath = null;
        string Folder(int port) => Path.Combine(root, port.ToString());
        string FileAt(int port) => Path.Combine(Folder(port), "profits.jsonl");
        string Old(string hand, long value, long time) => JsonSerializer.Serialize(new {
            Hand = hand, Players = new[] { new { Nick="飞鱼", Profit=value, Reached=time }, new { Nick="Dealer", Profit=-value, Reached=time } }
        }) + "\n";
        foreach (int n in new[] { 29375, 29376, 29377 }) Directory.CreateDirectory(Folder(n));
        string first = Old("A", 150, 1);
        File.WriteAllText(FileAt(29375), first + Old("B", 120, 2));
        File.WriteAllText(FileAt(29376), Old("C", -40, 3));
        File.WriteAllText(FileAt(29377), first);
        // Legacy import remains testable only in explicitly isolated old-format boards.
        using (var a = new SharedBoard(29375, Folder(29375), path, [Folder(29377)], quickOnly:false))
        using (var b = new SharedBoard(29376, Folder(29376), path, quickOnly:false))
        {
            var draft = State(a);
            Check(draft.NeedsImport && a.BeginDeal() == 0);
            a.Preview(draft);
            Check(!draft.Exclusions && draft.Preview.Contains("重复 1 手") && draft.ImportBlock == null);
            var request = Request(draft, true);
            a.Maintain(request, out var old);
            Check(File.Exists(old));
            Check(a.Rankings().Leaders.Single().Profit == 80 && b.Rankings().Leaders.Single().Profit == 80);
            Check(!State(b).NeedsImport && State(b).Content == 3);
            a.Maintain(request, out _);
            Check(State(a).Content == 3);
            Check(State(a).Ports.SequenceEqual(new[] {29375,29376}));
            var before = Request(State(a));
            Check(b.Publish(1, 0, "", 0, "", true));
            Check(State(a).ClearBlock.Contains("29376"));
            Reject(() => a.Maintain(before, out _));
            Check(b.Publish(0, 1, "other", 0, "", false));
            Check(State(a).ClearBlock.Contains("其他客户端"));
            Check(b.Publish(0, 0, "", 0, "", false));
            Reject(() => a.Maintain(before, out _));
            var fresh = Request(State(a));
            fresh.Confirmation = "29375";
            Reject(() => a.Maintain(fresh, out _));
            fresh.Confirmation = "清空共享榜";
            a.Maintain(fresh, out string backup);
            Check(File.Exists(backup) && State(b).Total == 0 && State(b).Epoch == fresh.Epoch+1);
            restorePath = backup;
            Reject(() => SharedBoard.Restore(path, backup, true));
            using var snapshot = new BoardDb(backup, snapshot:true);
            Check(snapshot.Value<int>("SELECT profit FROM totals WHERE nick='飞鱼'") == 80);
            Check(!State(a).NeedsImport);
        }
        Console.WriteLine("PASS migration +150 -30 -40, overlapping sources, preview, cross-port blockers, snapshot and reset");
        Process Launch(int n, int amount)
        {
            var si = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "--board-worker", root, n.ToString(), amount.ToString() }) si.ArgumentList.Add(arg);
            return Process.Start(si);
        }
        using var one = Launch(29101, 120);
        using var two = Launch(29102, -40);
        await Task.WhenAll(one.WaitForExitAsync(), two.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(60));
        Check(one.ExitCode == 0 && two.ExitCode == 0);
        using (var db = new SharedBoard(29375, Folder(29375), path))
        {
            var stamp = State(db);
            Check(!stamp.NeedsImport && stamp.Content == 200 && db.Rankings().Leaders.Single().Profit == 8000);
            using (var data = db.Open()) Check(data.Value<long>("SELECT SUM(profit) FROM totals") == 0);
            var order = Request(stamp);
            db.Maintain(order, out string copy);
            Check(State(db).Total == 0);
            var live = State(db);
            var newDeal = Score(live, 17);
            db.Enqueue(newDeal);
            db.Maintain(order, out var previous);
            Check(previous == copy && db.Rankings().Leaders.Single().Profit == 17);
            using (var write = db.Open(true))
            {
                Reject(() => Apply(write, Score(stamp, 1000)));
                Reject(() => Apply(write, newDeal with { Time = 321 }));
            }
            db.Enqueue(Score(live, 55, 100, "Alex"));
            db.Enqueue(Score(live, 55, 110, "alex"));
            db.Enqueue(Score(live, 0, 120, "Alex"));
            db.Enqueue(Score(live, 1, 60, "Alex"));
            using (var data = db.Open()) Check(data.Value<long>("SELECT reached FROM totals WHERE nick='Alex'") == 100);
            for (int i = 0; i < 104; i++) db.Enqueue(Score(live, 12, 121+i, "昵称" + (char)(0x4e00+i)));
            Check(State(db).Ranked == 100 && State(db).Total == 108);
            Check(db.Rankings().Leaders[0].Nick == "Alex" && db.Rankings().Leaders[1].Nick == "alex");
            var held = Score(live, 1);
            using (var write = db.Open(true)) db.Enqueue(held);
            Check(db.Pending == 1 && !db.Healthy && db.BeginDeal() == 0);
        }
        using (var restart = new SharedBoard(29375, Folder(29375), path))
        {
            Check(restart.Healthy && restart.Rankings().Leaders.Single(s=>s.Nick=="飞鱼").Profit == 18);
            var data = Path.Combine(path, "board.sqlite");
            File.Move(data, data+".lost");
            Reject(()=>restart.Rankings());
            Check(!State(restart).DataPresent);
            File.Copy(data+".lost", data);
            Reject(()=>restart.Rankings());
            File.Delete(data);
            File.Move(data+".lost",data);
            Check(State(restart).Total == 108);
        }
        Console.WriteLine("PASS separate writers +8000, 200 commits + 200 retries, delayed events, ledger replacement, outbox restart and ranking boundaries");
        SharedBoard.Restore(path, restorePath, true);
        using (var restored = new SharedBoard(29378, Folder(29378), path))
        {
            Check(State(restored).Epoch > 3 && State(restored).Ports.SequenceEqual(new[] {29378}));
            Check(restored.Rankings().Leaders.Single().Profit == 80);
            string before = File.ReadAllText(FileAt(29375));
            File.AppendAllText(FileAt(29375), Old("D", 125, 5));
            var draft = State(restored);
            Check(draft.NeedsImport && restored.BeginDeal() == 0);
            restored.Preview(draft);
            Check(!draft.Exclusions && draft.Preview.Contains("新增 1 手"));
            var outdated = Request(draft, true);
            File.AppendAllText(FileAt(29375), Old("E", 130, 6));
            Reject(()=>restored.Maintain(outdated, out _));
            draft = State(restored);
            restored.Preview(draft);
            restored.Maintain(Request(draft,true), out _);
            Check(restored.Rankings().Leaders.Single().Profit == 90);
        }
        // A truncated source requires specific acknowledgement. A duplicate ID
        // with different deltas must block the entire import, not just one row.
        Directory.CreateDirectory(Folder(29380));
        File.WriteAllText(FileAt(29380), "{bad");
        using (var verify = new SharedBoard(29380, Folder(29380), path, quickOnly:false))
        {
            var draft = State(verify);
            verify.Preview(draft);
            Check(draft.Exclusions);
            var approve = Request(draft,true);
            approve.Confirmation = "确认合并";
            Reject(()=>verify.Maintain(approve, out _));
            approve = Request(draft,true);
            verify.Maintain(approve, out _);
            Check(!State(verify).NeedsImport && verify.Rankings().Leaders.Single().Profit == 90);
        }
        Directory.CreateDirectory(Folder(29381));
        File.WriteAllText(FileAt(29381), Old("A", 160, 1));
        using (var conflict = new SharedBoard(29381, Folder(29381), path, quickOnly:false))
        {
            var preview = State(conflict);
            conflict.Preview(preview);
            Check(preview.ImportBlock.Contains("冲突"));
            Reject(()=>conflict.Maintain(Request(preview,true),out _));
            Check(State(conflict).Total == 2);
        }
        Console.WriteLine("PASS offline restore with fresh epoch, stale preview, append-only migration, explicit exclusion and conflicting history");
    }
}
