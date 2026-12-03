using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Tests;

public sealed class ActivityServiceTests : IDisposable
{
    private readonly SqliteFixture fixture = new();

    [Fact]
    public async Task ScheduleUsesLatestActualCompletionAndFallsBackWhenLogIsEmpty()
    {
        var activity = await fixture.Activities.CreateAsync(new("Replace HVAC filter", null,
            new(3, "months", "2027-03-01")));
        Assert.Equal("2027-03-01", activity.NextDueDate);
        var latest = await fixture.Entries.CreateAsync(new(activity.Id, "2027-03-15", null));
        var backdated = await fixture.Entries.CreateAsync(new(activity.Id, "2027-02-28", null));
        Assert.Equal("2027-06-15", (await fixture.Activities.GetAsync(activity.Id)).NextDueDate);
        Assert.Equal("2027-06-15", Assert.Single((await fixture.Activities.ListAsync()).Items).NextDueDate);
        await fixture.Entries.UpdateAsync(latest.Id, new(activity.Id, "2027-03-31", null));
        Assert.Equal("2027-06-30", (await fixture.Activities.GetAsync(activity.Id)).NextDueDate);
        await fixture.Entries.DeleteAsync(latest.Id);
        Assert.Equal("2027-05-28", (await fixture.Activities.GetAsync(activity.Id)).NextDueDate);
        await fixture.Entries.DeleteAsync(backdated.Id);
        Assert.Equal("2027-03-01", (await fixture.Activities.GetAsync(activity.Id)).NextDueDate);
    }

    [Theory]
    [InlineData(0, "months", "2027-03-01")]
    [InlineData(1000, "months", "2027-03-01")]
    [InlineData(3, "fortnights", "2027-03-01")]
    [InlineData(3, "months", "2027-02-29")]
    public async Task InvalidSchedulesAreRejected(int interval, string unit, string firstDueDate)
    {
        await SqliteFixture.ErrorAsync(422, () => fixture.Activities.CreateAsync(new("Inspection", null,
            new(interval, unit, firstDueDate))));
    }

    [Fact]
    public async Task CrudTrimsNamesClearsOptionalTextAndPreservesArchiveState()
    {
        var created = await fixture.Activities.CreateAsync(new("  Inspection  ", "description"));
        Assert.True(created.Id > 0);
        Assert.Equal("Inspection", created.Name);
        Assert.Equal(created, await fixture.Activities.GetAsync(created.Id));
        var archived = await fixture.Activities.ArchiveAsync(created.Id);
        Assert.Equal(archived, await fixture.Activities.ArchiveAsync(created.Id));
        var updated = await fixture.Activities.UpdateAsync(created.Id, new("Updated", null));
        Assert.True(updated.IsArchived);
        Assert.Null(updated.Description);
        Assert.Empty((await fixture.Activities.ListAsync()).Items);
        Assert.Equal(updated, Assert.Single((await fixture.Activities.ListAsync(includeArchived: true)).Items));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    public async Task BlankNameIsSemanticValidation(string? name)
    {
        var error = await SqliteFixture.ErrorAsync(422, () => fixture.Activities.CreateAsync(new(name, null)));
        Assert.Equal(ErrorCode.VALIDATION_ERROR, error.Code);
    }

    [Fact]
    public async Task ExactNameAndDescriptionLimitsAreAcceptedAndExcessRejected()
    {
        await fixture.Activities.CreateAsync(new(new string('a', 200), new string('d', 2000)));
        await SqliteFixture.ErrorAsync(422, () => fixture.Activities.CreateAsync(new(new string('a', 201), null)));
        await SqliteFixture.ErrorAsync(422, () => fixture.Activities.CreateAsync(new("Name", new string('d', 2001))));
        var activity = await fixture.Activities.CreateAsync(new("Name", null));
        await SqliteFixture.ErrorAsync(422, () => fixture.Activities.UpdateAsync(activity.Id, new(" ", null)));
    }

    [Fact]
    public async Task TextIsParameterizedAndOptionalTextIsNotSilentlyTrimmed()
    {
        const string text = "'); DROP TABLE Activities; --";
        var activity = await fixture.Activities.CreateAsync(new(text, "  " + text));
        Assert.Equal(text, activity.Name);
        Assert.Equal("  " + text, (await fixture.Activities.GetAsync(activity.Id)).Description);
        Assert.Equal(1, (await fixture.Activities.ListAsync()).TotalCount);
    }

    [Fact]
    public async Task PaginationIsStableAscendingAndAllowsEmptyPages()
    {
        var ids = new List<long>();
        for (var index = 0; index < 5; index++)
        {
            ids.Add((await fixture.Activities.CreateAsync(new($"Activity {index}", null))).Id);
        }
        var page = await fixture.Activities.ListAsync(2, 2);
        Assert.Equal(ids.Skip(2).Take(2), page.Items.Select(activity => activity.Id));
        Assert.Equal(5, page.TotalCount);
        Assert.Equal(2, page.Page);
        Assert.Equal(2, page.PageSize);
        var empty = await fixture.Activities.ListAsync(10, 2);
        Assert.Empty(empty.Items);
        Assert.Equal(5, empty.TotalCount);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    [InlineData(int.MaxValue, 100)]
    public async Task InvalidOrOverflowingPaginationIsBadRequest(int page, int size)
    {
        await SqliteFixture.ErrorAsync(400, () => fixture.Activities.ListAsync(page, size));
        await SqliteFixture.ErrorAsync(400, () => fixture.Entries.ListAsync(new(page, size)));
    }

    [Fact]
    public async Task MaximumPageSizeAndNonOverflowingLargePageAreValid()
    {
        Assert.Empty((await fixture.Activities.ListAsync(int.MaxValue, 1)).Items);
        Assert.Empty((await fixture.Activities.ListAsync(1, 100)).Items);
    }

    [Theory]
    [InlineData(0, 400)]
    [InlineData(-1, 400)]
    [InlineData(long.MaxValue, 404)]
    public async Task InvalidAndMissingIdsHaveDistinctErrors(long id, int status)
    {
        await SqliteFixture.ErrorAsync(status, () => fixture.Activities.GetAsync(id));
        await SqliteFixture.ErrorAsync(status, () => fixture.Activities.UpdateAsync(id, new("Name", null)));
        await SqliteFixture.ErrorAsync(status, () => fixture.Activities.ArchiveAsync(id));
    }

    public void Dispose() => fixture.Dispose();
}