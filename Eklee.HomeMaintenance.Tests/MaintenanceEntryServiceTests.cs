using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Tests;

public sealed class MaintenanceEntryServiceTests : IDisposable
{
    private readonly SqliteFixture fixture = new();

    [Fact]
    public async Task CrudReassignmentAndArchivePreserveHistory()
    {
        var first = await fixture.Activities.CreateAsync(new("First", null));
        var second = await fixture.Activities.CreateAsync(new("Second", null));
        var entry = await fixture.Entries.CreateAsync(new(first.Id, "2024-02-29", "notes"));
        Assert.Equal(entry, await fixture.Entries.GetAsync(entry.Id));
        await fixture.Activities.ArchiveAsync(first.Id);
        Assert.Single((await fixture.Entries.ListAsync(new(ActivityId: first.Id))).Items);
        var retained = await fixture.Entries.UpdateAsync(entry.Id, new(first.Id, "2026-01-01", null));
        Assert.Null(retained.Notes);
        var moved = await fixture.Entries.UpdateAsync(entry.Id, new(second.Id, "2026-01-02", "changed"));
        Assert.Equal(second.Id, moved.ActivityId);
        await fixture.Activities.ArchiveAsync(second.Id);
        await fixture.Entries.DeleteAsync(entry.Id);
        Assert.True((await fixture.Activities.GetAsync(second.Id)).IsArchived);
        await SqliteFixture.ErrorAsync(404, () => fixture.Entries.GetAsync(entry.Id));
        await SqliteFixture.ErrorAsync(404, () => fixture.Entries.DeleteAsync(entry.Id));
    }

    [Fact]
    public async Task MissingAndArchivedReferencesAreRejectedWithoutPartialWrites()
    {
        var active = await fixture.Activities.CreateAsync(new("Active", null));
        var archived = await fixture.Activities.CreateAsync(new("Archived", null));
        await fixture.Activities.ArchiveAsync(archived.Id);
        await SqliteFixture.ErrorAsync(404, () => fixture.Entries.CreateAsync(new(long.MaxValue, "2026-01-01", null)));
        await SqliteFixture.ErrorAsync(409, () => fixture.Entries.CreateAsync(new(archived.Id, "2026-01-01", null)));
        var entry = await fixture.Entries.CreateAsync(new(active.Id, "2026-01-01", null));
        await SqliteFixture.ErrorAsync(409, () => fixture.Entries.UpdateAsync(entry.Id, new(archived.Id, "2026-01-02", null)));
        await SqliteFixture.ErrorAsync(404, () => fixture.Entries.UpdateAsync(entry.Id, new(long.MaxValue, "2026-01-02", null)));
        Assert.Equal(entry, await fixture.Entries.GetAsync(entry.Id));
        Assert.Equal(1, (await fixture.Entries.ListAsync(new())).TotalCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2025-02-29")]
    [InlineData("2026-04-31")]
    [InlineData("2026-1-01")]
    [InlineData(" 2026-01-01")]
    [InlineData("2026-01-01 ")]
    [InlineData("2026-01-01T00:00:00Z")]
    [InlineData("0000-01-01")]
    [InlineData("2026-13-01")]
    public async Task InvalidCalendarDatesAreRejectedInCreateAndUpdate(string? date)
    {
        await SqliteFixture.ErrorAsync(422, () => fixture.Entries.CreateAsync(new(1, date, null)));
        await SqliteFixture.ErrorAsync(422, () => fixture.Entries.UpdateAsync(1, new(1, date, null)));
    }

    [Theory]
    [InlineData("0001-01-01")]
    [InlineData("9999-12-31")]
    [InlineData("2024-02-29")]
    public async Task ValidCalendarBoundaryDatesRoundTrip(string date)
    {
        var activity = await fixture.Activities.CreateAsync(new("Activity", null));
        var entry = await fixture.Entries.CreateAsync(new(activity.Id, date, new string('n', 4000)));
        Assert.Equal(date, CalendarDate.Format((await fixture.Entries.GetAsync(entry.Id)).MaintenanceDate));
        await SqliteFixture.ErrorAsync(422, () => fixture.Entries.CreateAsync(new(activity.Id, date, new string('n', 4001))));
    }

    [Fact]
    public async Task NotesAreParameterizedAndActivityIdMustBePositive()
    {
        var activity = await fixture.Activities.CreateAsync(new("Activity", null));
        const string notes = "'); DELETE FROM MaintenanceEntries; --";
        var entry = await fixture.Entries.CreateAsync(new(activity.Id, "2026-01-01", notes));
        Assert.Equal(notes, (await fixture.Entries.GetAsync(entry.Id)).Notes);
        await SqliteFixture.ErrorAsync(422, () => fixture.Entries.CreateAsync(new(0, "2026-01-01", null)));
        await SqliteFixture.ErrorAsync(422, () => fixture.Entries.CreateAsync(new(-1, "2026-01-01", null)));
    }

    [Fact]
    public async Task HistoryUsesInclusiveBoundsDescendingDateAndIdAndStablePages()
    {
        var first = await fixture.Activities.CreateAsync(new("First", null));
        var second = await fixture.Activities.CreateAsync(new("Second", null));
        var older = await fixture.Entries.CreateAsync(new(first.Id, "2026-01-01", null));
        var middle = await fixture.Entries.CreateAsync(new(first.Id, "2026-01-02", null));
        var tie = await fixture.Entries.CreateAsync(new(first.Id, "2026-01-02", null));
        var newest = await fixture.Entries.CreateAsync(new(second.Id, "2026-01-03", null));
        var all = await fixture.Entries.ListAsync(new());
        Assert.Equal(new[] { newest.Id, tie.Id, middle.Id, older.Id }, all.Items.Select(entry => entry.Id));
        var filtered = await fixture.Entries.ListAsync(new(ActivityId: first.Id, FromDate: "2026-01-01", ToDate: "2026-01-02"));
        Assert.Equal(new[] { tie.Id, middle.Id, older.Id }, filtered.Items.Select(entry => entry.Id));
        var exact = await fixture.Entries.ListAsync(new(FromDate: "2026-01-02", ToDate: "2026-01-02"));
        Assert.Equal(2, exact.TotalCount);
        var page = await fixture.Entries.ListAsync(new(2, 2));
        Assert.Equal(new[] { middle.Id, older.Id }, page.Items.Select(entry => entry.Id));
        Assert.Equal(4, page.TotalCount);
        Assert.Empty((await fixture.Entries.ListAsync(new(10, 2))).Items);
        Assert.Empty((await fixture.Entries.ListAsync(new(ActivityId: long.MaxValue))).Items);
        Assert.Equal(1, (await fixture.Entries.ListAsync(new(FromDate: "2026-01-03"))).TotalCount);
        Assert.Equal(1, (await fixture.Entries.ListAsync(new(ToDate: "2026-01-01"))).TotalCount);
    }

    [Theory]
    [InlineData("bad", null)]
    [InlineData(null, "2025-02-29")]
    [InlineData("2026-01-02", "2026-01-01")]
    [InlineData("", null)]
    public async Task InvalidHistoryDateBoundsAreBadRequest(string? from, string? to)
    {
        await SqliteFixture.ErrorAsync(400, () => fixture.Entries.ListAsync(new(FromDate: from, ToDate: to)));
    }

    [Theory]
    [InlineData(0, 400)]
    [InlineData(-1, 400)]
    [InlineData(long.MaxValue, 404)]
    public async Task InvalidAndMissingTargetIdsAreRejected(long id, int status)
    {
        await SqliteFixture.ErrorAsync(status, () => fixture.Entries.GetAsync(id));
        await SqliteFixture.ErrorAsync(status, () => fixture.Entries.UpdateAsync(id, new(1, "2026-01-01", null)));
        await SqliteFixture.ErrorAsync(status, () => fixture.Entries.DeleteAsync(id));
        if (id <= 0)
        {
            await SqliteFixture.ErrorAsync(400, () => fixture.Entries.ListAsync(new(ActivityId: id)));
        }
    }

    [Fact]
    public async Task ConcurrentArchivalAndCreationNeverAllowAnEntryAfterArchive()
    {
        for (var index = 0; index < 10; index++)
        {
            var activity = await fixture.Activities.CreateAsync(new($"Race {index}", null));
            using var gate = new Barrier(2);
            var archive = Task.Run(async () =>
            {
                Assert.True(gate.SignalAndWait(TimeSpan.FromSeconds(10)));
                await fixture.Activities.ArchiveAsync(activity.Id);
            });
            var create = Task.Run(async () =>
            {
                Assert.True(gate.SignalAndWait(TimeSpan.FromSeconds(10)));
                try
                {
                    await fixture.Entries.CreateAsync(new(activity.Id, "2026-01-01", null));
                    return true;
                }
                catch (ApiException exception)
                {
                    Assert.Equal(409, exception.StatusCode);
                    return false;
                }
            });
            await Task.WhenAll(archive, create);
            Assert.True((await fixture.Activities.GetAsync(activity.Id)).IsArchived);
            var history = await fixture.Entries.ListAsync(new(ActivityId: activity.Id));
            Assert.Equal(await create ? 1 : 0, history.TotalCount);
            await SqliteFixture.ErrorAsync(409, () => fixture.Entries.CreateAsync(new(activity.Id, "2026-01-01", null)));
        }
    }

    [Fact]
    public async Task CountAndItemsShareASnapshotDuringConcurrentWrites()
    {
        var activity = await fixture.Activities.CreateAsync(new("Snapshot", null));
        await using (var connection = await fixture.OpenAsync())
        {
            using var wal = Eklee.HomeMaintenance.Services.SqliteDatabase.Command(connection, null, "PRAGMA journal_mode = WAL;");
            await wal.ExecuteScalarAsync();
        }
        using var gate = new Barrier(2);
        var writer = Task.Run(async () =>
        {
            for (var index = 0; index < 25; index++)
            {
                Assert.True(gate.SignalAndWait(TimeSpan.FromSeconds(10)));
                var entry = await fixture.Entries.CreateAsync(new(activity.Id, "2026-01-01", null));
                await fixture.Entries.DeleteAsync(entry.Id);
            }
        });
        var reader = Task.Run(async () =>
        {
            for (var index = 0; index < 25; index++)
            {
                Assert.True(gate.SignalAndWait(TimeSpan.FromSeconds(10)));
                var page = await fixture.Entries.ListAsync(new(PageSize: 100));
                Assert.Equal(page.TotalCount, page.Items.Count);
            }
        });
        await Task.WhenAll(writer, reader);
        Assert.Empty((await fixture.Entries.ListAsync(new())).Items);
    }

    public void Dispose() => fixture.Dispose();
}