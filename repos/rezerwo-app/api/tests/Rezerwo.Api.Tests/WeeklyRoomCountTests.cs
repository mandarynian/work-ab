using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

// Office week: Monday 06:00 office local time (inclusive) to next Monday 06:00 (exclusive),
// confirmed bookings only, by starts_at_utc. Seeded rooms: 1-5 Warszawa (6 inactive), 7-9 Lisboa.
// In November Warszawa is UTC+1 and Lisboa UTC+0; around 2026-10-25 both switch to winter time.
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private sealed class Scenario : IDisposable
    {
        public ApiFactory App { get; } = new();
        public HttpClient Client { get; }

        public Scenario(string nowUtc, params (int Room, string Start, string Status)[] bookings)
        {
            // Clock before the factory default (2026-12-01) and before the first CreateClient().
            App.Clock.AdjustTime(DateTimeOffset.Parse(nowUtc));
            Client = App.CreateClient();
            Client.DefaultRequestHeaders.Add("X-User-Id", "1");
            using var c = App.Services.GetRequiredService<Db>().Open();
            c.Execute("DELETE FROM bookings");
            foreach (var (room, start, status) in bookings)
            {
                var s = DateTime.Parse(start, null, System.Globalization.DateTimeStyles.AdjustToUniversal
                    | System.Globalization.DateTimeStyles.AssumeUniversal);
                c.Execute(
                    "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                        + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,"
                        + "created_at_utc,cancelled_at_utc) VALUES(@room,1,1,'t',1,@s,@e,@status,0,0,@created,NULL)",
                    new
                    {
                        room,
                        s = s.ToString("yyyy-MM-dd HH:mm:ss"),
                        e = s.AddHours(1).ToString("yyyy-MM-dd HH:mm:ss"),
                        status,
                        created = s.AddDays(-10).ToString("yyyy-MM-dd HH:mm:ss"),
                    }
                );
            }
        }

        public async Task<Dictionary<int, int>> CountsAsync(string query = "")
        {
            var rooms = await Client.GetFromJsonAsync<JsonElement[]>("/rooms" + query);
            return rooms!.ToDictionary(
                r => r.GetProperty("id").GetInt32(),
                r => r.GetProperty("weekly_booking_count").GetInt32()
            );
        }

        public void Dispose()
        {
            Client.Dispose();
            App.Dispose();
        }
    }

    [Test]
    public async Task Counts_confirmed_bookings_in_each_office_week_with_exact_boundaries()
    {
        // Wed 2026-11-18 12:00Z. Warszawa week: 11-16 05:00Z .. 11-23 05:00Z.
        // Lisboa week: 11-16 06:00Z .. 11-23 06:00Z.
        using var s = new Scenario(
            "2026-11-18T12:00:00Z",
            (1, "2026-11-16T05:00:00Z", "confirmed"), // start of week, included
            (1, "2026-11-23T04:59:00Z", "confirmed"), // last minute of week, included
            (1, "2026-11-23T05:00:00Z", "confirmed"), // end of week, excluded
            (1, "2026-11-16T04:59:00Z", "confirmed"), // before the week, excluded
            (2, "2026-11-23T05:30:00Z", "confirmed"), // after Warszawa end (in Lisboa week), excluded
            (3, "2026-11-16T05:30:00Z", "confirmed"), // in Warszawa week
            (3, "2026-11-17T09:00:00Z", "cancelled"), // cancelled, excluded
            (4, "2026-11-16T04:00:00Z", "confirmed"), // overlaps the week but started before, excluded
            (5, "2026-11-18T09:00:00Z", "cancelled"), // only cancelled -> zero
            (6, "2026-11-18T09:00:00Z", "confirmed"), // inactive room, not listed
            (7, "2026-11-16T06:00:00Z", "confirmed"), // Lisboa start, included
            (7, "2026-11-23T05:59:00Z", "confirmed"), // Lisboa last minute, included
            (7, "2026-11-23T06:00:00Z", "confirmed"), // Lisboa end, excluded
            (7, "2026-11-16T05:59:00Z", "confirmed"), // before Lisboa start, excluded
            (8, "2026-11-16T05:30:00Z", "confirmed"), // before Lisboa start (in Warszawa week), excluded
            (9, "2026-11-23T05:30:00Z", "confirmed") // in Lisboa week
        );

        var counts = await s.CountsAsync();

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 2,
                    [2] = 0,
                    [3] = 1,
                    [4] = 0,
                    [5] = 0,
                    [7] = 2,
                    [8] = 0,
                    [9] = 1,
                }
            )
        );
    }

    [Test]
    public async Task Rooms_without_matching_bookings_stay_listed_with_zero()
    {
        using var s = new Scenario("2026-11-18T12:00:00Z");

        var counts = await s.CountsAsync();

        Assert.That(counts.Keys, Is.EquivalentTo(new[] { 1, 2, 3, 4, 5, 7, 8, 9 }));
        Assert.That(counts.Values, Is.All.EqualTo(0));
    }

    [Test]
    public async Task Monday_before_0600_office_time_still_counts_previous_week()
    {
        // Mon 2026-11-23 04:30Z = 05:30 in Warszawa and 04:30 in Lisboa: both still in the previous week.
        using var s = new Scenario(
            "2026-11-23T04:30:00Z",
            (1, "2026-11-22T12:00:00Z", "confirmed"), // previous week, counted
            (1, "2026-11-23T04:10:00Z", "confirmed"), // Monday 05:10 local, still previous week, counted
            (1, "2026-11-23T05:10:00Z", "confirmed"), // new week in Warszawa, excluded now
            (7, "2026-11-22T12:00:00Z", "confirmed"), // counted
            (7, "2026-11-23T05:10:00Z", "confirmed") // Monday 05:10 Lisboa, previous week, counted
        );

        var counts = await s.CountsAsync();

        Assert.That(counts[1], Is.EqualTo(2));
        Assert.That(counts[7], Is.EqualTo(2));
        Assert.That(counts[2], Is.EqualTo(0));
    }

    [Test]
    public async Task Offices_switch_to_the_new_week_at_their_own_0600()
    {
        // Mon 2026-11-23 05:30Z = 06:30 in Warszawa (new week) and 05:30 in Lisboa (previous week).
        using var s = new Scenario(
            "2026-11-23T05:30:00Z",
            (1, "2026-11-22T12:00:00Z", "confirmed"), // Warszawa previous week, excluded
            (1, "2026-11-23T05:10:00Z", "confirmed"), // Warszawa new week, counted
            (7, "2026-11-22T12:00:00Z", "confirmed"), // Lisboa previous week, counted
            (7, "2026-11-23T05:10:00Z", "confirmed"), // Lisboa previous week, counted
            (7, "2026-11-23T06:10:00Z", "confirmed"), // Lisboa next week, excluded
            (8, "2026-11-23T06:10:00Z", "confirmed") // Lisboa next week, excluded
        );

        var counts = await s.CountsAsync();

        Assert.That(counts[1], Is.EqualTo(1));
        Assert.That(counts[7], Is.EqualTo(2));
        Assert.That(counts[8], Is.EqualTo(0));
    }

    [Test]
    public async Task Week_boundaries_follow_local_time_across_daylight_saving_change()
    {
        // Wed 2026-10-21. DST ends 2026-10-25. Warszawa week: 10-19 04:00Z (UTC+2) .. 10-26 05:00Z (UTC+1), 169 h.
        // Lisboa week: 10-19 05:00Z (UTC+1) .. 10-26 06:00Z (UTC+0).
        using var s = new Scenario(
            "2026-10-21T12:00:00Z",
            (1, "2026-10-19T04:00:00Z", "confirmed"), // included
            (1, "2026-10-19T03:59:00Z", "confirmed"), // excluded
            (1, "2026-10-26T04:59:00Z", "confirmed"), // included (a fixed +1 h offset would exclude it wrongly)
            (1, "2026-10-26T05:00:00Z", "confirmed"), // excluded
            (7, "2026-10-19T05:00:00Z", "confirmed"), // included
            (7, "2026-10-19T04:59:00Z", "confirmed"), // excluded
            (7, "2026-10-26T05:59:00Z", "confirmed"), // included
            (7, "2026-10-26T06:00:00Z", "confirmed") // excluded
        );

        var counts = await s.CountsAsync();

        Assert.That(counts[1], Is.EqualTo(2));
        Assert.That(counts[7], Is.EqualTo(2));
    }

    [Test]
    public async Task Office_and_equipment_filters_still_work_and_return_exact_counts()
    {
        using var s = new Scenario(
            "2026-11-18T12:00:00Z",
            (1, "2026-11-17T09:00:00Z", "confirmed"),
            (2, "2026-11-17T09:00:00Z", "confirmed"),
            (2, "2026-11-18T09:00:00Z", "confirmed"),
            (8, "2026-11-17T09:00:00Z", "confirmed"),
            (9, "2026-11-17T09:00:00Z", "cancelled")
        );

        Assert.That(
            await s.CountsAsync("?officeId=2"),
            Is.EqualTo(new Dictionary<int, int> { [7] = 0, [8] = 1, [9] = 0 })
        );
        // "tablica": Wisła(1), Odra(2), Warta(3), Douro(8); Bzura(6) is inactive. Case-insensitive.
        Assert.That(
            await s.CountsAsync("?equipment=TABLICA"),
            Is.EqualTo(new Dictionary<int, int> { [1] = 1, [2] = 2, [3] = 0, [8] = 1 })
        );
        Assert.That(
            await s.CountsAsync("?officeId=2&equipment=Tablica"),
            Is.EqualTo(new Dictionary<int, int> { [8] = 1 })
        );
    }

    [Test]
    public async Task Only_rooms_list_returns_weekly_booking_count()
    {
        using var s = new Scenario("2026-11-18T12:00:00Z");

        var availability = await s.Client.GetStringAsync("/rooms/1/availability?date=2026-11-18");
        var offices = await s.Client.GetStringAsync("/offices");

        Assert.That(availability, Does.Not.Contain("weekly_booking_count"));
        Assert.That(offices, Does.Not.Contain("weekly_booking_count"));
        Assert.That(
            await s.Client.GetStringAsync("/rooms"),
            Does.Contain("\"weekly_booking_count\":0")
        );
    }
}
