using FamiljeKoll.Domain.Enums;
using FamiljeKoll.Domain.Models;
using FamiljeKoll.Repository;
using FamiljeKoll.Repository.Repositories;
using FamiljeKoll.Service.Dtos;
using FamiljeKoll.Service.Implementations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace FamiljeKoll.Service.UnitTests;

public sealed class ActivityServiceTests : IDisposable
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");
    private readonly FamiljeKollDbContext _db;
    private readonly ActivityService _svc;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
    private readonly Member _ella = new() { Name = "Ella", Color = "#FFD54F" };
    private readonly Member _max = new() { Name = "Max", Color = "#81C784" };

    public ActivityServiceTests()
    {
        _conn.Open();
        _db = new FamiljeKollDbContext(new DbContextOptionsBuilder<FamiljeKollDbContext>().UseSqlite(_conn).Options);
        _db.Database.EnsureCreated();
        _db.Members.AddRange(_ella, _max);
        _db.SaveChanges();
        _svc = new ActivityService(new ActivityRepository(_db), new MemberRepository(_db), new CategoryRepository(_db), _time);
    }

    public void Dispose() { _db.Dispose(); _conn.Dispose(); }

    private static SaveActivityDto Dto(DateOnly date, params Guid[] members) =>
        new() { Title = "Vattna blommor", Date = date, MemberIds = members.ToList() };

    private static readonly DateOnly Sunday = new(2026, 11, 22);

    [Fact]
    public async Task Create_Single_HasNoPattern()
    {
        var created = await _svc.CreateAsync(Dto(Sunday, _ella.Id));
        var a = Assert.Single(created);
        Assert.Null(a.RecurringPatternId);
        Assert.Equal([_ella.Id], a.MemberIds);
    }

    [Fact]
    public async Task Create_EveryOtherWeekWithEndDate_GeneratesRowsPerOccurrence()
    {
        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Weeks;
        dto.Interval = 2;
        dto.EndDate = Sunday.AddDays(28);
        var created = await _svc.CreateAsync(dto);
        Assert.Equal(3, created.Count);
        Assert.Single(created.Select(c => c.RecurringPatternId).Distinct());
    }

    [Fact]
    public async Task Create_WithoutEndDate_FillsTwelveMonthWindow()
    {
        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Weeks;
        dto.Interval = 1;
        var created = await _svc.CreateAsync(dto);
        Assert.InRange(created.Count, 52, 54);
    }

    [Fact]
    public async Task UpdateSeries_ChangesThisAndFollowing_ButNotEarlier()
    {
        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Weeks;
        dto.Interval = 1;
        dto.EndDate = Sunday.AddDays(21);
        var series = await _svc.CreateAsync(dto);

        var edit = Dto(series[1].Date, _max.Id);
        edit.Title = "Städa";
        await _svc.UpdateSeriesAsync(series[1].Id, edit);

        var all = await _svc.GetRangeAsync(Sunday, Sunday.AddDays(30), null, null);
        Assert.Equal("Vattna blommor", all[0].Title);
        Assert.All(all.Skip(1), a => { Assert.Equal("Städa", a.Title); Assert.Equal([_max.Id], a.MemberIds); });
    }

    [Fact]
    public async Task UpdateSeries_ChangedFrequency_RegeneratesFromThisOccurrence()
    {
        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Weeks;
        dto.Interval = 2;
        dto.EndDate = Sunday.AddDays(56);
        var series = await _svc.CreateAsync(dto); // Sunday +0, +14, +28, +42, +56
        await _svc.SetDoneAsync(series[2].Id, new SetDoneDto(true, _ella.Id));

        var edit = Dto(series[1].Date);
        edit.Frequency = RecurringFrequency.Weeks;
        edit.Interval = 1;
        edit.EndDate = Sunday.AddDays(56);
        var result = await _svc.UpdateSeriesAsync(series[1].Id, edit);

        var all = await _svc.GetRangeAsync(Sunday, Sunday.AddDays(60), null, null);
        // Sunday stays in the old series; weekly from +14 to +56 in the new one.
        Assert.Equal(new[] { 0, 2, 3, 4, 5, 6, 7, 8 }.Select(w => Sunday.AddDays(7 * w)), all.Select(a => a.Date));
        Assert.Equal(2, all[0].Recurrence!.Interval);
        Assert.Equal(Sunday.AddDays(13), all[0].Recurrence!.EndDate);
        Assert.All(all.Skip(1), a => Assert.Equal(1, a.Recurrence!.Interval));
        Assert.Single(all.Skip(1).Select(a => a.RecurringPatternId).Distinct());

        var done = Assert.Single(all, a => a.IsDone);
        Assert.Equal(series[2].Id, done.Id);
        Assert.Equal(all.Count - 1, result!.Count);
    }

    [Fact]
    public async Task UpdateSeries_ChangedOpenEndedFrequency_StopsExtendingOldSeries()
    {
        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Weeks;
        dto.Interval = 1;
        var series = await _svc.CreateAsync(dto);

        var edit = Dto(series[2].Date);
        edit.Frequency = RecurringFrequency.Weeks;
        edit.Interval = 2;
        await _svc.UpdateSeriesAsync(series[2].Id, edit);

        _time.Advance(TimeSpan.FromDays(60));
        await _svc.ExtendOpenEndedSeriesAsync();

        var all = await _svc.GetRangeAsync(Sunday, Sunday.AddDays(400), null, null);
        Assert.Equal(2, all.Count(a => a.Recurrence!.Interval == 1));
        var later = all.Where(a => a.Date >= series[2].Date).Select(a => a.Date).ToList();
        Assert.All(later.Zip(later.Skip(1)), p => Assert.Equal(14, p.Second.DayNumber - p.First.DayNumber));
        Assert.Null(all[^1].Recurrence!.EndDate);
    }

    [Fact]
    public async Task UpdateSeries_SameFrequency_KeepsSeries()
    {
        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Weeks;
        dto.Interval = 1;
        dto.EndDate = Sunday.AddDays(21);
        var series = await _svc.CreateAsync(dto);

        var edit = Dto(series[1].Date);
        edit.Title = "Städa";
        edit.Frequency = RecurringFrequency.Weeks;
        edit.Interval = 1;
        edit.EndDate = Sunday.AddDays(21);
        await _svc.UpdateSeriesAsync(series[1].Id, edit);

        var all = await _svc.GetRangeAsync(Sunday, Sunday.AddDays(30), null, null);
        Assert.Equal(series.Select(s => s.Id), all.Select(a => a.Id));
        Assert.Single(all.Select(a => a.RecurringPatternId).Distinct());
    }

    [Fact]
    public async Task DeleteSeries_RemovesThisAndFollowing()
    {
        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Weeks;
        dto.Interval = 1;
        dto.EndDate = Sunday.AddDays(21);
        var series = await _svc.CreateAsync(dto);

        Assert.True(await _svc.DeleteSeriesAsync(series[2].Id));
        Assert.Equal(2, (await _svc.GetRangeAsync(Sunday, Sunday.AddDays(30), null, null)).Count);
    }

    [Fact]
    public async Task SetDone_RecordsWhoAndUndoClearsIt()
    {
        var a = (await _svc.CreateAsync(Dto(Sunday))).Single();
        var done = await _svc.SetDoneAsync(a.Id, new SetDoneDto(true, _ella.Id));
        Assert.True(done!.IsDone);
        Assert.Equal(_ella.Id, done.CompletedByMemberId);

        var undone = await _svc.SetDoneAsync(a.Id, new SetDoneDto(false, null));
        Assert.False(undone!.IsDone);
        Assert.Null(undone.CompletedByMemberId);
    }

    [Fact]
    public async Task MemberFilter_IncludesWholeFamilyActivities()
    {
        await _svc.CreateAsync(Dto(Sunday, _ella.Id));
        await _svc.CreateAsync(Dto(Sunday, _max.Id));
        await _svc.CreateAsync(Dto(Sunday));
        var forElla = await _svc.GetRangeAsync(Sunday, Sunday, _ella.Id, null);
        Assert.Equal(2, forElla.Count);
    }

    [Fact]
    public async Task UnknownMemberOrBadEndDate_IsRejected()
    {
        await Assert.ThrowsAsync<ValidationFailedException>(() => _svc.CreateAsync(Dto(Sunday, Guid.NewGuid())));

        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Days;
        dto.EndDate = Sunday.AddDays(-1);
        await Assert.ThrowsAsync<ValidationFailedException>(() => _svc.CreateAsync(dto));
    }

    [Fact]
    public async Task ExtendOpenEndedSeries_AddsOccurrencesAsTimePasses()
    {
        var dto = Dto(Sunday);
        dto.Frequency = RecurringFrequency.Weeks;
        dto.Interval = 1;
        var before = (await _svc.CreateAsync(dto)).Count;

        _time.Advance(TimeSpan.FromDays(90));
        await _svc.ExtendOpenEndedSeriesAsync();

        var all = await _db.Activities.CountAsync();
        Assert.True(all > before);
        Assert.Equal(all, await _db.Activities.Select(a => a.Date).Distinct().CountAsync());
    }
}
