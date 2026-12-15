using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Finance.Weeks;

namespace Rezerwo.Api.Rooms;

[ApiController, Route("rooms")]
public class RoomsController(Db db, TimeProvider time) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<Room>> List(
        [FromQuery] int? officeId,
        [FromQuery] string? equipment
    )
    {
        await using var c = db.Open();
        var rows = await c.QueryAsync<RoomRow>(
            "SELECT r.id,r.office_id,r.name,r.capacity,r.hourly_rate_minor,r.equipment,r.is_active,"
                + "o.time_zone "
                + "FROM rooms r JOIN offices o ON o.id=r.office_id "
                + "WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1",
            new { officeId }
        );
        var roomRows = rows.ToList();
        var now = time.GetUtcNow();
        var counts = new Dictionary<int, int>();
        foreach (var zoneId in roomRows.Select(r => r.time_zone).Distinct())
        {
            var (startUtc, endUtc) = WeekBoundsUtc(
                now,
                TimeZoneInfo.FindSystemTimeZoneById(zoneId)
            );
            var zoneCounts = await c.QueryAsync<CountRow>(
                "SELECT b.room_id, COUNT(*) AS cnt FROM bookings b "
                    + "JOIN rooms r ON r.id=b.room_id JOIN offices o ON o.id=r.office_id "
                    + "WHERE o.time_zone=@zoneId AND b.status='confirmed' "
                    + "AND b.starts_at_utc >= @startUtc AND b.starts_at_utc < @endUtc "
                    + "GROUP BY b.room_id",
                new { zoneId, startUtc, endUtc }
            );
            foreach (var z in zoneCounts)
                counts[z.room_id] = z.cnt;
        }
        return roomRows.Select(r => new
            {
                r,
                Equipment = JsonSerializer.Deserialize<string[]>(r.equipment ?? "[]")
                    ?? Array.Empty<string>(),
            })
            .Where(r =>
                equipment is null
                || r.Equipment.Contains(equipment, StringComparer.OrdinalIgnoreCase)
            )
            .Select(r => new Room(
                r.r.id,
                r.r.office_id,
                r.r.name,
                r.r.capacity,
                r.r.hourly_rate_minor,
                r.Equipment.Length > 0 ? r.Equipment : null,
                r.r.is_active != 0,
                counts.GetValueOrDefault(r.r.id)
            ));
    }

    // Office week: Monday 06:00 local time (inclusive) to next Monday 06:00 (exclusive).
    // Boundaries are computed in local time and only then converted to UTC (DST-safe).
    private static (DateTime StartUtc, DateTime EndUtc) WeekBoundsUtc(
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var daysSinceMonday = ((int)local.DayOfWeek + 6) % 7;
        if (daysSinceMonday == 0 && local.TimeOfDay < TimeSpan.FromHours(6))
            daysSinceMonday = 7;
        var start = DateTime.SpecifyKind(
            local.Date.AddDays(-daysSinceMonday).AddHours(6),
            DateTimeKind.Unspecified
        );
        var end = DateTime.SpecifyKind(start.AddDays(7), DateTimeKind.Unspecified);
        return (
            TimeZoneInfo.ConvertTimeToUtc(start, zone),
            TimeZoneInfo.ConvertTimeToUtc(end, zone)
        );
    }

    [HttpGet("{id:int}/availability")]
    public async Task<IActionResult> Availability(int id, [FromQuery] DateOnly date)
    {
        await using var c = db.Open();
        var zoneId = await c.ExecuteScalarAsync<string>(
            "SELECT o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE r.id=@id",
            new { id }
        );
        if (zoneId is null)
            return new NotFoundResult();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var localStart = new DateTimeOffset(
            date.ToDateTime(TimeOnly.MinValue),
            zone.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue))
        ).ToUniversalTime();
        var day = FinanceWeek.LocalDay(localStart, zone);
        var localEnd = FinanceWeek.FollowingMidnightUtc(day, zone);
        var rows = await c.QueryAsync<object>(
            "SELECT starts_at_utc startsAtUtc,ends_at_utc endsAtUtc FROM bookings "
                + "WHERE room_id=@id AND status='confirmed' AND starts_at_utc < @end "
                + "AND ends_at_utc > @start ORDER BY starts_at_utc",
            new
            {
                id,
                start = localStart.UtcDateTime,
                end = localEnd.UtcDateTime,
            }
        );
        return Ok(rows);
    }
}

file sealed record RoomRow(
    int id,
    int office_id,
    string name,
    int capacity,
    int hourly_rate_minor,
    string? equipment,
    int is_active,
    string time_zone
);

file sealed record CountRow(int room_id, int cnt);
