# REZ-101: wspólna mapa wpływu (analiza równoległa)

Podstawa: plan `REZ-101-with-lsp.md`. Trzej agenci (tylko odczyt, bez uruchamiania testów i kontenerów) przeanalizowali osobno `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports`. Poprzedniej analizy (`REZ-101-impact.md`) nie czytałem, agenci też nie.
Reguła wiążąca (decyzja uczestnika, źródło OpenWiki): tydzień = poniedziałek 06:00 czasu lokalnego biura do następnego poniedziałku 06:00, koniec wyłączny; `confirmed`, po `starts_at_utc`. Samej OpenWiki nie weryfikowałem.

Oznaczenia: **U** = ustalenie (widziane w kodzie lub dokumencie), **P** = przypuszczenie lub niezweryfikowane (w tym wszystko, co wynika tylko z sondy DLL opisanej w planie).

## Wniosek

1. Zmiana w API (`GET /rooms`) dotyka kodu tylko w `rezerwo-app/api` (3 pliki), a poza nim jednego testu kontraktu w `rezerwo-e2e`. `web/` pole zignoruje.
2. `rezerwo-reports` liczy tydzień od 00:00 i **da inne wyniki niż API** dla rezerwacji z poniedziałku 00:00–06:00 czasu biura. REZ-101 tego nie obejmuje. Rozjazd z raportem wymaga osobnej decyzji i zadania.
3. Największe ryzyko techniczne to poleganie na `FinanceWeek` (DLL bez źródeł). Jego zachowanie znamy wyłącznie z sondy w planie (P).

## rezerwo-app

| Plik | Symbol | Skutek | Status |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | `Room` (l. 3) | Dodać `int weekly_booking_count` (nazwa do decyzji). Jedyny `new Room(` jest w `RoomsController.cs:35`. | KONIECZNE, U |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | konstruktor `RoomsController(Db db)` (l. 11) | Dodać `TimeProvider`. Singleton jest już zarejestrowany w `Program.cs:10`. | KONIECZNE, U |
| tamże | `List` (l. 14-44), `RoomRow` (l. 78) | `RoomRow` nie ma strefy, zapytanie nie łączy `offices`. Dodać strefę biura, granice tygodnia osobno dla biura, zliczanie `confirmed` w `[start,end)`, brak wpisu = 0, nowy argument w `new Room(...)`. | KONIECZNE, U |
| tamże | `Availability` (l. 46-75) | Jedyne użycia `FinanceWeek` w `src` (`:61` `LocalDay`, `:62` `FollowingMidnightUtc`), do granic dnia. Nie zmieniać; nie zmieniać też wspólnego helpera. | poza zakresem, U |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `LocalDay`, `Bounds`, `FollowingMidnightUtc` | Brak źródeł. Wg planu `LocalDay` zwraca `DateOnly` (nie UTC) i nie przesuwa dnia o 06:00, a `Bounds` daje czas lokalny z `Kind=Unspecified`. Krok 2 oryginalnego planu jest więc błędny. Bezpieczniejsza alternatywa: granice z `TimeZoneInfo` w kodzie (wzór `OccupancyWindow.ForOffice`, ale 06:00). | U (użycie), P (zachowanie) |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `ForOffice` | Tydzień od 00:00. Wywoływany tylko z `OccupancyWindowTests.cs:13-14`, nie z kodu produkcyjnego. Nie zmieniać; ryzyko ponownego użycia z błędną regułą. | U |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs` | seed | WAW `Europe/Warsaw` (sale 1-6, sala 6 nieaktywna), LIS `Europe/Lisbon` (sale 7-9). 20 przyszłych rezerwacji `confirmed` w dniach 2-6.12 przy zegarze 2026-12-01 (po 4 na salę 1-5), godziny 9/11/13/15 UTC. `now.Date` to dzień UTC. | U |
| `api/db/migrations/001_init.up.sql` | `offices.time_zone`, `bookings.starts_at_utc`, indeks `ix_bookings_room_time` | Nowa migracja niepotrzebna. | U |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs` | `Clock` (`FakeTimeProvider`, 2026-12-01T09:00Z) | Zegar podmieniany w DI (l. 26-27). Seed wykonuje się przy pierwszym `CreateClient()`, więc `AdjustTime` przed nim przesuwa też daty seeda, po nim nie. | U |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs` | testy `/rooms` | Sprawdzają status 200 i pola przez `JsonElement`. Dodatkowe pole ich nie psuje. | U |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | nowy plik | Wymagany przez ticket i `api/AGENTS.md` (zmiana kontraktu = test HTTP). | KONIECZNE, U |
| `web/packages/api-client/src/index.ts` | `ApiRoom`, `mapRoom`, `getRooms` (l. 48-53, 76) | Pola wybierane jawnie, nieznane ignorowane. `index.test.ts:19-21` zostaje zielony, dopóki `mapRoom` się nie zmieni. Pokazanie licznika to osobne zadanie. | poza zakresem, U |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `ISOWeek` | Niezależny „tydzień” rozliczeń. Nie ruszać (Billing wymaga osobnych testów). | poza zakresem, U |

Serializacja nazwy pola: w `api/src` nie ma konfiguracji JSON (grep po `Json|Naming|snake` trafia tylko w `JsonSerializer` dla `equipment`). Istniejące pola `office_id` i `hourly_rate_minor` idą dosłownie, więc `weekly_booking_count` powinno wyjść tak samo, ale potwierdzi to dopiero test HTTP (P).

## rezerwo-e2e

| Plik | Symbol | Skutek | Status |
|---|---|---|---|
| `tests/api-rooms.spec.ts` | test „GET /rooms zwraca uzgodniony zestaw pól sali” (l. 14-22) | Porównuje dokładną listę 7 kluczy, więc po dodaniu pola będzie czerwony. Projekt `api` uruchamia się tylko przy `REZERWO_API_URL` (`playwright.config.ts`), więc domyślny `npm test` tego nie złapie. | U |
| `playwright.config.ts` | warunek `apiUrl` | Czy CI ustawia `REZERWO_API_URL`, nie wiadomo (workflow nie czytany). | U (warunek), P (CI) |
| `tests/admin-rooms.spec.ts` | „pokazuje sale biura i przełącza miasta” | Zależy od 4 kolumn tabeli i liczby wierszy. Brak wpływu, dopóki UI nie dostanie kolumny z licznikiem. Działa na danych mock. | U |
| `tests/booking.spec.ts` | oba testy | Tryb mock, bez `/rooms` z API. Brak wpływu. | U |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | Martwy plik (nikt nie importuje). Granica 00:00 (`2026-12-13T23:00:00Z`) i nazwa `bookings_in_week`. Rozbieżny z regułą 06:00. | U |
| `tests/fixtures/admin-kpi.json`, `finance-csv.ts`, `dashboard-calendar.ts` | — | Martwe, kodują granice północy lokalnej, dzienne zestawienia lub koniec włączny (`endDateInclusive: true`). | U |
| `tests/support/booking-summary.ts` | `ledgerBucket` | Martwy, liczy poniedziałek kalendarzowy bez 06:00. | U |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | Martwy, bez związku z licznikiem. | U |

Zasady: `rezerwo-e2e/AGENTS.md` zabrania zmian domenowych w tym repo, a root `AGENTS.md` w W5 pozwala zmieniać tylko kod aplikacji. Poprawka `api-rooms.spec.ts` wymaga więc wyraźnej decyzji uczestnika.

## rezerwo-reports

| Plik | Symbol | Skutek | Status |
|---|---|---|---|
| `definicje.md` | „Week”, „Bookings in a week” (l. 5-11) | Definicja 00:00–koniec niedzieli, sprzeczna z regułą 06:00. | U |
| `definicje.md` | „Field name in other systems” (l. 21-23) | Wymaga `bookings_in_week` dla API i eksportów; plan używa `weekly_booking_count`. | U |
| `raport_tygodniowy.py` | `_week_bounds` (l. 20-25) | `time.min` = granica 00:00. Raport i API zliczą inaczej rezerwacje z pon 00:00–06:00. Rozwiązanie z czasem lokalnym przed konwersją do UTC zachowa poprawne DST. | U |
| tamże | `rows_for_report`, `local_day` (l. 59-64) | Bez `--tydzien` dzień to lokalna data „teraz”. W poniedziałek 00:00–06:00 daje nowy tydzień, a wg 06:00 powinien być poprzedni. Znaczenie `--tydzien <dzień>` dla tego okna wymaga decyzji. | U (mechanizm), P (interpretacja) |
| tamże | filtr `start <= booking < end`, `status='confirmed'`, aktywne sale, 0 | Zgodne z `[start,end)`, anulowane pomijane. | U |
| tamże | `rows_as_json` | Klucz `bookings_in_week` zgodny z `definicje.md`, niezgodny z nazwą w planie API. | U |
| `exports/finance_partition.py` | `partition_key`, `_EPOCH` | Tydzień od poniedziałku po samej dacie, bez 06:00. Nazwa sugeruje finanse, ale to nie licznik rezerwacji; kto go używa, nie wiadomo. | U (kod), P (związek z regułą) |
| `exports/rolling_activity.py` | `last_week_activity` | Okno kroczące 7 dni, nie dotyczy. | U |
| `sql/office_utilization.sql`, `room_history.sql`, `manager_digest.sql` | tygodnie wg dnia lokalnego lub `date_trunc('week')` | Granularność dnia, 00:00, nie da się wyrazić 06:00. `manager_digest.sql` to składnia PostgreSQL. Tabele `room_occupancy_day`, `booking_fact`, `room_source` nie występują w migracjach aplikacji. | U (SQL i brak tabel w grepie), P (martwe lub zewnętrzne) |
| `sql/data_freshness.sql` | `datetime('now','-7 days')` | Okno kroczące, nie dotyczy. | U |

Decyzje właściciela definicji (nie programisty): zmiana `definicje.md` na 06:00, nazwa pola, czy `finance_partition.py` ma podążać za regułą, znaczenie `--tydzien` dla poniedziałku przed 06:00. Zgodność z raportem to w REZ-100 „później”, więc zmiana reports prawdopodobnie jest osobnym zadaniem (wg raportu agenta, nie sprawdzałem REZ-100 sam).

## Zależności między repo

- `GET /rooms` (app) → `api-rooms.spec.ts` (e2e): zmiana zestawu kluczy.
- Reguła tygodnia: `RoomsController.List` (06:00) ↔ `_week_bounds` w `raport_tygodniowy.py` (00:00) ↔ `definicje.md` (00:00). Epik REZ-100 wymaga zgodności.
- Nazwa pola: plan `weekly_booking_count` ↔ `definicje.md`, `rows_as_json`, fixture e2e `bookings_in_week`.

## Luki w testach

**app (brakujące scenariusze, do napisania w `WeeklyRoomCountTests`):**
1. Jawne identyfikatory i liczniki: sale 1-5 (WAW) po 4 i sale 7-9 (LIS) po 0 przy zegarze domyślnym. To rachunek z kodu seeda, nie uruchomiony.
2. Granice dla Warszawy (06:00 = 05:00Z zimą) i Lizbony (06:00Z zimą), cztery punkty na biuro: start−1 s, start, koniec−1 s, koniec. Te same chwile UTC mają dawać różne wyniki dla obu biur.
3. `now` w poniedziałek 00:00–06:00 lokalnie (np. WAW `2026-12-07T04:30Z`) musi wskazywać poprzedni tydzień.
4. Tygodnie z DST (WAW 2026-03-23 i 2026-10-19, wg planu 167 i 169 h) oraz przypadek letni.
5. Anulowana rezerwacja, rezerwacja zaczęta przed tygodniem i nachodząca, sala z zerem, filtry `officeId` i `equipment` (wielkość liter), sala nieaktywna poza listą.
6. Kolejność `Clock.AdjustTime` względem pierwszego `CreateClient()`. Czy `ApiFactory` daje dostęp do bazy do wstawiania rezerwacji, nie wiadomo (pole prywatne wg agenta).
7. Zablokować zachowanie DLL testami granicznymi (P).

**e2e:**
- Nic nie sprawdza wartości licznika, tylko kształt kluczy. Test z `REZERWO_API_URL` jest pomijany po cichu. E2E nie steruje zegarem API, więc sensowna jest tylko kontrola typu (liczba całkowita, ≥ 0) i obecności pola. Granice zostają w testach .NET.
- Nic nie wykryje rozjazdu z raportem. Martwe fixtures z granicą 00:00 mogłyby zamrozić złą regułę, gdyby ktoś je podłączył.

**reports:**
- Testy kodujące 00:00, które trzeba będzie świadomie zmienić przy przejściu na 06:00: `test_report_shows_new_week_at_0030_on_monday_office_time`, `test_boundary_and_dst_week_end_are_local_boundaries`. Pozostałe (`starts_not_created_at`, cancelled, JSON, brak aktywnych sal) używają środka tygodnia.
- Brakuje: granic 06:00, pon 00:00–06:00 jako `now` i jako rezerwacji, DST przy 06:00, drugiego biura, testu zgodności z API, formatu `starts_at_utc` ze spacją.
- Pliki `sql/*.sql` nie są testowane (`pytest.ini`: `testpaths = tests`) i nie pasują do schematu SQLite (P: martwe lub zewnętrzne).

## Otwarte decyzje

1. Nazwa pola: `weekly_booking_count` czy `bookings_in_week`. Przed implementacją, bo to kontrakt.
2. Poprawka `api-rooms.spec.ts` w e2e (wymaga zgody uczestnika wg zasad repo).
3. Czy i kiedy dopasować raport i `definicje.md` do 06:00 (osobne zadanie, właściciel definicji).
4. Granice tygodnia: `FinanceWeek.Bounds` z `LocalDay(now.AddHours(-6))` czy własne obliczenie z `TimeZoneInfo` (agent app rekomenduje własne jako bardziej przejrzyste, plan woli DLL; to P).

## Czego nie zweryfikowano

- Nic nie uruchamiano: ani testów, ani sondy DLL, ani kontenera. Zachowanie `FinanceWeek` i wartości 167/169 h pochodzą z planu.
- OpenWiki (źródło reguły 06:00) nie było sprawdzane w tej analizie.
- Workflow CI, konfiguracja `ApiFactory` pod kątem wstawiania danych, pełna treść `finance-csv.ts` i `admin-kpi.json` poza tym, co zgłosił agent e2e.
