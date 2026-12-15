# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.
Reguła tygodnia: poniedziałek 06:00 czasu biura, koniec wyłączny (szczegóły w `REZ-101.md`).

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez `JOIN offices` i projekcję `RoomRow`.
Dla każdej strefy wyznacz tydzień: `FinanceWeek.LocalDay(now, zone)` zwraca `DateOnly`, w poniedziałek przed 06:00 czasu biura cofnij dzień o 1,
`FinanceWeek.Bounds(dzień, zone)` daje granice w czasie lokalnym, które zamień na UTC przez `TimeZoneInfo.ConvertTimeToUtc`.
Porównaj granice UTC (jako `DateTime`) z `starts_at_utc`, z `confirmed` i przedziałem `[początek, koniec)`.
Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`. Nie zmieniaj `Availability`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `int weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia (06:00 włączone, następny poniedziałek 06:00 wyłączone),
poniedziałek 00:00-06:00 jako `now`, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
