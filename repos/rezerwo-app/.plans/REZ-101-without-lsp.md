# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem, bez LSP)

Status: poprawiona kopia `REZ-101.md`. Oryginał niezmieniony (poza wcześniejszym rozstrzygnięciem reguły tygodnia, PR #22).

Metoda weryfikacji: odczyt kodu (`RoomsController`, `RoomModels`, `Db`, `SqliteExtensions`, migracja `001_init`, `ApiFactory`, testy), odczyt `OpenWiki` oraz sprawdzenie zachowania `Rezerwo.Finance.Weeks.dll` i `FakeTimeProvider` przez refleksję i wywołanie w kontenerze `work-ab-dotnet` (`dotnet run` na pliku skryptu). Bez LSP. Testów API nie uruchamiałem (nie ma jeszcze implementacji).

## Zakres (bez zmian względem oryginału)

Zwracaj `weekly_booking_count` (int) dla każdej aktywnej sali z `GET /rooms`, w istniejącym typie `Room`.
Sale bez pasujących rezerwacji zostają z zerem. Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają jak dotąd.
Nie zmieniaj tras administracyjnych, dostępności ani innych tras. UI, wykresy i eksporty poza zakresem.

## Reguła tygodnia

Źródło: OpenWiki MCP, wiki `workshop`, `openwiki/week-policy.md`, sekcja `finance-week`.
Tydzień biura: od poniedziałku 06:00 czasu lokalnego biura do 06:00 następnego poniedziałku (koniec wyłączny). Strefa każdego biura osobno. Liczymy potwierdzone rezerwacje po `starts_at_utc`.

## Weryfikacja kroków oryginalnego planu

| Krok | Ocena | Co pokazuje kod |
|---|---|---|
| 1. `TimeProvider` | Poprawny | `Program.cs` rejestruje `TimeProvider` jako singleton, `ApiFactory` podmienia go na `FakeTimeProvider`. Wystarczy `RoomsController(Db db, TimeProvider time)`. |
| 2. `FinanceWeek.LocalDay(now, zone)` zwraca UTC `DateTime` | **Błędny** | `LocalDay(DateTimeOffset, TimeZoneInfo)` zwraca `DateOnly` (lokalny dzień kalendarzowy). Nie zwraca chwili UTC. |
| 2. „od niej wyznacz początek i koniec tygodnia w UTC” | **Niepełny** | Granice daje `FinanceWeek.Bounds(DateOnly, TimeZoneInfo)`. Zwraca `(DateTime, DateTime)` w czasie **lokalnym** (`Kind=Unspecified`): poniedziałek 06:00 do następnego poniedziałku 06:00. |
| 3. „użyj granic bez dodatkowego przeliczania strefy” | **Błędny** | Granice z `Bounds` są lokalne. Przed porównaniem z `starts_at_utc` trzeba je zamienić na UTC przez `TimeZoneInfo.ConvertTimeToUtc(x, zone)`. Użycie ich wprost przesunęłoby tydzień o 1 h (Warszawa) lub 0 h (Lizbona zimą) i zepsuło DST. |
| 4. Zliczanie po `starts_at_utc` | Poprawny, z zastrzeżeniem | Kolumny to `TEXT`. Sqlite zapisuje `DateTime` jako `yyyy-MM-dd HH:mm:ss`, tak samo jak seed i `Availability`. Parametry zapytania muszą być `DateTime` (`.UtcDateTime`), nie napisami ISO z `T`/`Z`. |
| 5. Zero dla sal bez rezerwacji | Poprawny | `GROUP BY` po `bookings` nie zwróci sal z zerem, więc zeruj z mapy po stronie C# (`GetValueOrDefault(roomId)`) albo użyj podzapytania. |
| 6. Mapowanie na `Room` | Poprawny | `Room` jest tworzony w jednym miejscu (`RoomsController.List`). `AdminRoomsController` zwraca `{ id }` i `NoContent`, nie używa `Room`, więc jego odpowiedzi się nie zmienią. Serializacja zachowuje podkreślniki (jak `office_id`), więc nazwa `weekly_booking_count` wyjdzie bez zmian. |

## Brakujący przypadek: poniedziałek 00:00–05:59

`LocalDay` nie uwzględnia godziny odcięcia 06:00. Przykład (zmierzone): Warszawa, `2026-12-07T04:30Z` (05:30 lokalnie) daje `LocalDay = 2026-12-07`, a `Bounds(2026-12-07)` to tydzień zaczynający się dopiero o 06:00 tego dnia. Ta chwila leży więc jeszcze w poprzednim tygodniu finansowym.
Reguła: jeśli lokalny dzień to poniedziałek i lokalna godzina < 06:00, użyj dnia poprzedniego (`Bounds(niedziela)` zwraca poprzedni poniedziałek 06:00, sprawdzone).

## Poprawione kroki implementacji

1. Wstrzyknij `TimeProvider` do `RoomsController`. `now = time.GetUtcNow()`.
2. Rozszerz zapytanie sal o `JOIN offices o ON o.id = r.office_id` i pobierz `o.time_zone` (kolumny w istniejącym SQL są bez aliasu, dodaj `r.`). Dodaj `time_zone` do `RoomRow` (plik-lokalny rekord).
3. Dla każdej strefy (Warszawa i Lizbona, ewentualnie więcej) raz:
   - `local = TimeZoneInfo.ConvertTime(now, zone)`, `day = FinanceWeek.LocalDay(now, zone)`;
   - jeśli `day.DayOfWeek == Monday && local.TimeOfDay < 06:00`, to `day = day.AddDays(-1)`;
   - `(s, e) = FinanceWeek.Bounds(day, zone)`;
   - `startUtc = TimeZoneInfo.ConvertTimeToUtc(s, zone)`, `endUtc = TimeZoneInfo.ConvertTimeToUtc(e, zone)`.
4. Policz rezerwacje: `status = 'confirmed' AND starts_at_utc >= @startUtc AND starts_at_utc < @endUtc`, grupując po `room_id`, osobno dla biura każdej strefy (parametry jako `DateTime`). Wykorzystuje indeks `ix_bookings_room_time`.
5. Połącz z listą sal po `room_id`, brak wpisu to `0`. Zachowaj istniejące filtry (`is_active=1`, `officeId`, `equipment`).
6. Dodaj `int weekly_booking_count` jako ostatni parametr rekordu `Room` w `RoomModels.cs` i przekaż go w `RoomsController.List`.
7. Nie reużywaj `OccupancyWindow.ForOffice`. Liczy tydzień od północy (00:00), co jest inną definicją.

## Poprawione kryteria akceptacji i testy

- Framework testów to **NUnit** (jak `HttpSmokeTests`). Plik: `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`.
- `ApiFactory.Clock` to `FakeTimeProvider` z domyślnym czasem `2026-12-01T09:00:00Z`. `SetUtcNow` nie cofa czasu (rzuca `ArgumentOutOfRangeException`), ale **`Clock.AdjustTime(...)` istnieje i pozwala cofnąć czas** (sprawdzone). Zatem punkt oryginalnego planu o `AdjustTime` jest poprawny.
- Seed (`SeedAsync`) uruchamia się przy starcie hosta, na zegarze z tej chwili. Ustaw zegar **przed** pierwszym `CreateClient()`, albo uwzględnij zasiane dane. Z odczytu kodu seed, przy domyślnym zegarze, sale 1–5 mają po 4 potwierdzone rezerwacje na dni 2–6 grudnia 2026 (w tygodniu Warszawy), a sale 6–9 po zero. To wynik z czytania kodu, nie z uruchomienia.
- Rezerwacje na granicach (poniedziałek 06:00 lokalnie) nie przejdą przez `POST /bookings`: obowiązują godziny pracy biura 08:00–20:00 (`opens_at`/`closes_at`) i reguła co najmniej 30 min w przód. Wstawiaj je bezpośrednio do bazy przez `app.Services.GetRequiredService<Db>().Open()` i parametry `DateTime` (UTC).
- Przypadki do pokrycia, osobno dla Warszawy (`Europe/Warsaw`) i Lizbony (`Europe/Lisbon`):
  - początek tygodnia 06:00 lokalnie: włączony; ostatnia chwila przed następnym poniedziałkiem 06:00: włączona; dokładnie następny poniedziałek 06:00: wyłączony;
  - rezerwacja zaczęta przed tygodniem i nachodząca na niego: nie liczona;
  - rezerwacja `cancelled`: nie liczona;
  - sala bez rezerwacji: obecna, `weekly_booking_count = 0`;
  - „teraz” w poniedziałek między 00:00 a 06:00 lokalnie: liczy się poprzedni tydzień;
  - tydzień ze zmianą czasu (29 marca 2026, Europa): tydzień 06:00 do 06:00 ma 167 h (UTC), nie 168 h;
  - różnica stref: ta sama chwila UTC daje różne granice dla Warszawy i Lizbony (zimą 1 h różnicy);
  - filtry `officeId` i `equipment` (np. `?equipment=TABLICA`) nadal działają;
  - odpowiedź czytana jako `JsonElement` (bez nowego typu C#), z dokładnymi identyfikatorami sal i licznikami;
  - nowe pole tylko w `GET /rooms` (np. brak w odpowiedzi `availability`).

## Otwarte kwestie i sprzeczności (wymagają decyzji, plan ich nie rozstrzyga)

1. **06:00 czy 00:00.** `repos/rezerwo-reports/definicje.md` definiuje tydzień jako poniedziałek 00:00 do końca niedzieli. OpenWiki mówi 06:00. REZ-100 wymaga zgodności licznika z raportem tygodniowym, więc wyniki różnią się dla rezerwacji między poniedziałkiem 00:00 a 06:00. Plan stosuje OpenWiki.
2. **Nazwa pola.** Ticket i plan: `weekly_booking_count`. `definicje.md`: `bookings_in_week` dla API i eksportów.
3. **Dostęp (reguła 9 w REZ-100).** Licznik ma widzieć tylko office manager biura sali i administrator, także przez API. `GET /rooms` nie ma dziś `[Authorize]` z rolami: ma go tylko uwierzytelnienie nagłówkiem `X-User-Id`, a z listy korzysta też aplikacja pracownika. Dodanie pola dla wszystkich pokazałoby licznik pracownikom. Decyzja: ukrywać pole dla pracownika (np. `null`/brak) czy przesunąć do osobnej zmiany? REZ-101 tego nie mówi.
4. **Stare `OccupancyWindow` + test.** `Rooms/OccupancyWindow.cs` i `OccupancyWindowTests` zakładają tydzień od północy. Nie zmieniam ich w REZ-101, ale to trzecia, konkurencyjna definicja tygodnia w kodzie.
