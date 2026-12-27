// SQL that is queued with QueueSqlCommand and returns a row, such as select pg_notify(...), shifts every answer after it in the batch
// by one. So a save that should fail its concurrency check gives no error, and one that should work fails.
#:property PublishAot=false
#:project ../shared
#:package Marten

using JasperFx.Events.Projections;
using Marten;

const string notify = "notify offers, 'cab 12'", select = "select 1", selectNotify = "select pg_notify('offers', 'cab 12')";

await using var postgres = await Check.PostgresAsync();
await using var store = DocumentStore.For(opts =>
{
    opts.Connection(postgres.GetConnectionString());
    opts.DisableNpgsqlLogging = true;
    opts.Projections.Snapshot<Cab>(SnapshotLifecycle.Inline);
    opts.Schema.For<Driver>().UseOptimisticConcurrency(true);
});
await store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();

// Any error will do, so that Marten may also refuse the SQL
foreach (var (sql, before) in new[] { (notify, true), (select, false), (select, true), (selectNotify, true) })
{
    var (what, saw) = ($"a document that another session has changed, with \"{sql}\" queued {(before ? "before" : "after")} the Store", await LateSaveAsync(sql, before));
    if (sql == notify || !before) Check.Compare(what, !saw.StartsWith("no error"), saw);
    else Check.Expect(what, !saw.StartsWith("no error"), saw);
}

foreach (var sql in new[] { notify, selectNotify })
{
    var (what, saw) = ($"an appended event with an inline snapshot, beside \"{sql}\"", await AppendAsync(sql));
    if (sql == notify) Check.Compare(what, saw == "saved", saw);
    else Check.Expect(what, !saw.StartsWith(nameof(InvalidCastException)), saw);
}

return Check.Result();

async Task<string> LateSaveAsync(string sql, bool before)
{
    var id = Guid.NewGuid();
    await using (var session = store.LightweightSession())
    {
        session.Store(new Driver { Id = id, Name = "the first" });
        await session.SaveChangesAsync();
    }

    await using var late = store.LightweightSession();
    var mine = (await late.LoadAsync<Driver>(id))!;
    await using (var other = store.LightweightSession())
    {
        var theirs = (await other.LoadAsync<Driver>(id))!;
        theirs.Name = "the other session's";
        other.Store(theirs);
        await other.SaveChangesAsync();
    }

    var how = await SaysAsync(async () =>
    {
        if (before) late.QueueSqlCommand(sql);
        mine.Name = "its own";
        late.Store(mine);
        if (!before) late.QueueSqlCommand(sql);
        await late.SaveChangesAsync();
        return "no error";
    });
    await using var query = store.QuerySession();
    return $"{how}, and the document keeps {(await query.LoadAsync<Driver>(id))!.Name} name";
}

async Task<string> AppendAsync(string sql)
{
    var id = Guid.NewGuid();
    await using (var session = store.LightweightSession())
    {
        session.Events.StartStream<Cab>(id, new Started());
        await session.SaveChangesAsync();
    }

    return await SaysAsync(async () =>
    {
        await using var session = store.LightweightSession();
        var stream = await session.Events.FetchForWriting<Cab>(id);
        session.QueueSqlCommand(sql);
        stream.AppendOne(new Offered(1));
        await session.SaveChangesAsync();
        return "saved";
    });
}

static async Task<string> SaysAsync(Func<Task<string>> save)
{
    try { return await save(); }
    catch (Exception e) { return e is JasperFx.ConcurrencyException ? e.GetType().Name : $"{e.GetType().Name}: {e.Message.ReplaceLineEndings(" ")}"; }
}

public class Driver
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}

public record Started;
public record Offered(int No);

public class Cab
{
    public Guid Id { get; set; }
    public int Last { get; set; }
    public void Apply(Started e) { }
    public void Apply(Offered e) => Last = e.No;
}
