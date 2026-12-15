# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem i LSP)

Status: wersja robocza po weryfikacji `REZ-101.md` i `REZ-101-changes.md` z kodem. Nie implementować przed W4.

## Jak zweryfikowano

- Symbole C# sprawdzono przez `csharp-definition` w kontenerze `work-ab-dotnet`.
  W tym środowisku nie ma Dockera, jest Podman, a `podman compose` nie ma dostawcy compose.
  Zamiast `docker compose -f ../../compose.yml exec -T dotnet csharp-definition ...` użyto
  (z `repos/rezerwo-app`, w Git Bash z `MSYS_NO_PATHCONV=1`):
  `podman exec work-ab-dotnet csharp-definition api/src/Rezerwo.Api/Rooms/RoomsController.cs 61 31 metody`.
  Pierwsze wywołania bywają wolne (powyżej 120 s).
- LSP zwraca tylko sygnatury i listę metod, bez ciał. Zachowanie `FinanceWeek` (DLL bez źródeł)
  sprawdzono osobno małą sondą (konsola .NET w `/tmp` kontenera, już usunięta) wywołującą DLL
  dla Warszawy i Lizbony. Wyniki poniżej to obserwacje z tej sondy, nie dokumentacja.
- Pozostały kod (`RoomsController`, `Db`, `SqliteExtensions`, `Program`, schemat, testy, e2e, reports)
  przeczytano bezpośrednio. Nic nie uruchamiano poza sondą, więc testów nie wykonano.

## Zakres i reguły (bez zmian względem oryginału)

- `GET /rooms` zwraca dla każdej aktywnej sali `weekly_booking_count` (liczba całkowita), w typie `Room`.
- Sala bez pasujących rezerwacji zostaje na liście z zerem.
- Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają jak dotąd.
- Poza zakresem: panel UI, wykresy, eksport, inne trasy, administracja, dostępność.
- Liczymy rezerwacje `status='confirmed'` po `starts_at_utc` w przedziale `[początek, koniec)`.
- Tydzień finansowy biura: poniedziałek 06:00 czasu lokalnego biura do następnego poniedziałku 06:00 (koniec wyłączny).
  Źródło reguły: OpenWiki, `week-policy.md`, sekcja `finance-week`, zapisana w commicie `c625259`.
  Nie powtarzano tu weryfikacji tego źródła.

## Co się zgadza z kodem

| Założenie planu | Stan w kodzie |
|---|---|
| `RoomsController.List` zwraca `IEnumerable<Room>` | Tak, `RoomsController.cs:14`. |
| Filtry `officeId` i `equipment` | Tak. `officeId` w SQL, `equipment` w pamięci z `StringComparer.OrdinalIgnoreCase` (`:33`). Nie ruszać. |
| Tylko aktywne sale | Tak, `is_active=1` w SQL (`:22`). Sala 6 "Bzura" jest nieaktywna w seedzie i nie pojawi się na liście. |
| Zmiana typu `Room` nie dotknie innych tras | Tak. Jedyne użycie `Room` w `src` to `RoomModels.cs:3`, `RoomsController.cs:14` i konstruktor w `:35`. `AdminRoomsController` używa `RoomRequest` i zwraca `{ id }`. |
| `TimeProvider` można wstrzyknąć | Tak. `Program.cs:10` rejestruje singleton, a `BookingService`, `BillingService` i `MaintenanceService` biorą go w konstruktorze (primary constructor). Testy podmieniają go na `FakeTimeProvider` (`ApiFactory.cs:26-27`). |
| `ApiFactory.Clock.AdjustTime` | Metoda `AdjustTime(DateTimeOffset)` istnieje w `FakeTimeProvider` (LSP). Domyślny zegar to `2026-12-01T09:00:00Z` (wtorek). |
| Strefa biura dostępna z bazy | Tak, `offices.time_zone` (np. `Europe/Warsaw`, `Europe/Lisbon`). `RoomRow` jest `file sealed record` w `RoomsController.cs` i nie zawiera strefy. Wymaga JOIN albo osobnego zapytania o biura. |
| `starts_at_utc` w UTC | Tak, kolumna TEXT. Zapis idzie przez `DateTime` UTC lub handler `DateTimeOffset` (`Db.cs:125-128`, zapis `UtcDateTime`). |
| Seed tworzy dwa biura | Tak: WAW `Europe/Warsaw` (sale 1-6), LIS `Europe/Lisbon` (sale 7-9). |

## Poprawki do oryginalnego planu

1. **Krok 2 jest błędny co do typu.** Plan mówi, że `FinanceWeek.LocalDay(now, zone)` zwraca chwilę w UTC typu `DateTime`.
   LSP: `public static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)`.
   Zwraca lokalny dzień kalendarzowy (`DateOnly`), nie chwilę UTC. Nie da się z niego bezpośrednio
   porównywać `starts_at_utc`. To samo błędne założenie jest w `REZ-101-changes.md`.
2. **Pozostałe sygnatury `FinanceWeek` (LSP).**
   - `DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)`.
   - `(DateTime, DateTime) Bounds(DateOnly date, TimeZoneInfo zone)`. Wartość to krotka dwóch `DateTime`.
   - Obie istniejące w `Availability` wywołania (`:61-62`) używają `LocalDay` i `FollowingMidnightUtc`. Plan może zostawić ten endpoint bez zmian.
3. **Zachowanie `Bounds` (obserwacja z sondy).** Dla daty w danym tygodniu zwraca lokalny poniedziałek 06:00
   i następny poniedziałek 06:00, z `DateTimeKind.Unspecified`, czyli czas lokalny biura, nie UTC.
   - Środa 2026-12-02 i niedziela 2026-12-06 dają `2026-11-30 06:00 .. 2026-12-07 06:00`.
   - Poniedziałek 2026-12-07 daje `2026-12-07 06:00 .. 2026-12-14 06:00`.
   - Taki sam wynik dla Warszawy i Lizbony, więc wynik trzeba przeliczyć strefą biura:
     `TimeZoneInfo.ConvertTimeToUtc(local, zone)`. Plan mówi "bez dodatkowego przeliczania strefy", co jest błędne.
   - Sprawdzone tygodnie ze zmianą czasu (Warszawa 2026-10-19 i 2026-03-23) dają granice 06:00. Po konwersji do UTC
     tydzień z jesienną zmianą ma 169 godzin, a z wiosenną 167. Nie dodawać stałych godzin w UTC.
4. **Pułapka poniedziałku 00:00-06:00.** `LocalDay` zwraca dzień kalendarzowy wg północy lokalnej, bez przesunięcia o 06:00
   (sonda: Warszawa `2026-12-07T03:00Z` i `05:30Z` dają poniedziałek 2026-12-07).
   Naiwne `Bounds(LocalDay(now, zone), zone)` dla chwili w poniedziałek przed 06:00 lokalnie daje tydzień,
   który jeszcze się nie zaczął, zamiast poprzedniego. To dokładnie okno, którego dotyczy reguła finansowa.
   Poprawka: wyznaczać dzień odniesienia z `now` przesuniętego o -6 godzin, czyli `FinanceWeek.LocalDay(now.AddHours(-6), zone)`,
   albo pominąć DLL i policzyć granice samemu z `TimeZoneInfo` (jak `OccupancyWindow.ForOffice`, ale z początkiem 06:00).
   Rekomendacja: przesunięcie o -6 h i `Bounds`, bo spójne z DLL używanym w `Availability`. Oba warianty pokryć testem
   na granicy (patrz niżej). Przesunięcie nie koliduje ze zmianą czasu, bo zmiany DST wypadają w niedzielę w nocy,
   a przesuwamy tylko chwile z poniedziałku 00:00-06:00.
5. **Kroki implementacji (poprawione).**
   1. Wstrzyknąć `TimeProvider` do `RoomsController` (`RoomsController(Db db, TimeProvider time)`), `now = time.GetUtcNow()`.
   2. Pobrać aktywne sale z `time_zone` biura (JOIN `offices`) z istniejącymi filtrami.
   3. Dla każdej strefy (maksymalnie jedna na biuro) policzyć
      `(startLocal, endLocal) = FinanceWeek.Bounds(FinanceWeek.LocalDay(now.AddHours(-6), zone), zone)`
      i zamienić na UTC przez `TimeZoneInfo.ConvertTimeToUtc(..., zone)`.
   4. Zliczyć `status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end`, grupując po `room_id`,
      osobno dla każdego biura (inne granice). Parametry przekazać jako `DateTime` UTC. Format tekstu w SQLite
      (`yyyy-MM-dd HH:mm:ss`) porównuje się leksykograficznie poprawnie, tak jak w istniejących zapytaniach
      (`BookingService.cs:47-48`).
   5. Sale bez wyników dostają 0 (brak wpisu w słowniku to 0).
   6. Zmapować na `Room` z dodatkowym ostatnim argumentem `weekly_booking_count`.
6. **Zmiany w plikach (poprawione).**
   - `RoomsController.cs`: konstruktor, JOIN/zapytanie o strefę, obliczenie granic, zapytanie zliczające, konstruktor `Room` z nowym argumentem.
     Dalej nie tykać `Availability`.
   - `RoomModels.cs`: do `Room` dodać `int weekly_booking_count` jako ostatni parametr. Nikt inny nie wywołuje tego konstruktora (LSP/grep).
   - Nowy `tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`.
   - **Dodane:** `repos/rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza dokładny zestaw kluczy `Room`
     (`capacity, equipment, hourly_rate_minor, id, is_active, name, office_id`). Po dodaniu pola ten test będzie czerwony.
     Oryginalny plan tego nie wymienia. Zasada z roota (W5: "zmieniaj wyłącznie kod aplikacji") nie pozwala poprawić go po cichu,
     więc potrzebna decyzja uczestnika.

## Testy (uzupełnienia wynikające z kodu)

- Host i seed uruchamiają się przy pierwszym `CreateClient()` (`Program.cs:30-35`), a seed bierze `now` z zegara.
  Kolejność: `Clock.AdjustTime(...)` przed `CreateClient()` przesuwa też daty seedu, a po nim nie.
  Test musi ustalić, która kolejność jest zamierzona.
- Baseline z seedu przy domyślnym zegarze (`2026-12-01T09:00Z`), policzony z kodu, **nie uruchomiony**:
  20 rezerwacji `confirmed` na 2026-12-02..06 o 09/11/13/15 UTC w salach 1-5, po 4 na salę.
  Tydzień Warszawy to `2026-11-30 05:00Z .. 2026-12-07 05:00Z` (zima, UTC+1), więc sale 1-5 powinny mieć 4,
  sala 6 jest nieaktywna (poza listą), Lizbona (7-9) ma 0. Historyczne rezerwacje seedu są w listopadzie i nie wchodzą.
  Zweryfikować po pierwszym uruchomieniu testu.
- Warszawa: początek `2026-12-07 06:00` lokalnie to `05:00Z`. Lizbona (UTC+0 zimą): `06:00Z`. Dwie godziny różnicy w
  rezerwacjach na granicy dają różne wyniki dla obu biur (to sprawdza "osobne granice").
- Granice do testu dla każdego biura: start-1 s (poza), start (w), koniec-1 s (w), koniec (poza).
  Dodatkowo zegar `now` w poniedziałek przed 06:00 lokalnie (np. Warszawa `2026-12-07T04:30Z`), który ma wskazać
  poprzedni tydzień. To wychwyci pułapkę z pkt 4.
- Anulowana rezerwacja nie liczy się. Rezerwacja zaczęta przed tygodniem, a nachodząca na niego, nie liczy się.
- Weryfikować JSON jako `JsonElement` (jak `HttpSmokeTests`), bez nowego typu C#. Nagłówek `X-User-Id: 1`.
- Konkretne identyfikatory sal i ich liczniki sprawdzać jawnie (np. sale 1 i 7), nie tylko sumę.

## Sprzeczności, które zostają otwarte

1. ~~06:00 czy 00:00~~ **Rozstrzygnięte decyzją uczestnika: źródłem prawdy jest zawsze OpenWiki, czyli poniedziałek 06:00.**
   Rozbieżne definicje poza OpenWiki nie zmieniają planu: `repos/rezerwo-reports/definicje.md` ("Week", "Bookings in a week", 00:00),
   `OccupancyWindow.ForOffice` (00:00, nieużywane przez `RoomsController`) i fixture e2e `occupancy-response.ts`
   (granica `2026-12-13T23:00:00Z`, północ w Warszawie). Są poza zakresem REZ-101 i mogą później odbiegać od licznika
   dla rezerwacji między poniedziałkiem 00:00 a 06:00. Epik REZ-100 wymaga zgodności z raportem, więc warto to zgłosić właścicielowi raportu.
2. **Nazwa pola.** Plan używa `weekly_booking_count`, a `definicje.md` ("Field name in other systems") wymaga `bookings_in_week`
   dla API i eksportów. Ticket nie nazywa pola. Wymaga decyzji przed implementacją, bo to zmiana kontraktu.
3. ~~Czy `FinanceWeek` uwzględnia 06:00~~ rozstrzygnięte obserwacją: `Bounds` daje poniedziałek 06:00, ale `LocalDay`
   nie przesuwa dnia o 06:00 (poprawka 4). Zachowanie DLL zablokować testami granicznymi, bo nie ma źródeł ani dokumentacji.

## Niezweryfikowane

- Czy `AdjustTime` jest publiczne: LSP wypisuje tylko nazwy metod. Kompilacja testu to potwierdzi.
- Zachowanie `Bounds` poza sprawdzonymi datami i strefami (tylko Warszawa i Lizbona, 2026).
- Wyniki baseline z seedu i liczba godzin tygodnia po DST to rachunek z kodu i sondy, nie uruchomione testy.
