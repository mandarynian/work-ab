# REZ-101: mapa wpływu zmiany początku tygodnia

Zakres analizy: zmiana początku tygodnia z poniedziałku 00:00 (definicja w `rezerwo-reports`, `OccupancyWindow`) na poniedziałek 06:00 czasu lokalnego biura (OpenWiki `week-policy.md`, `finance-week`, przyjęte w planie REZ-101).
Zmienia się tylko godzina granicy. Dzień (poniedziałek) i strefa biura pozostają bez zmian.

Legenda: **USTALENIE** = potwierdzone w kodzie lub dokumentach, które przeczytałem. **PRZYPUSZCZENIE** = wniosek, którego nie sprawdziłem uruchomieniem lub którego źródła nie widziałem.

Nic nie uruchamiałem, kodu nie zmieniałem. Nie czytałem OpenWiki ani `.env`/`*.db`. Treść reguły 06:00 znam tylko z cytatu w planie.

## Najważniejszy wniosek

Dwie definicje tygodnia dają różne wyniki dla rezerwacji zaczynających się w poniedziałek między 00:00 a 06:00 czasu biura (i analogicznie w kolejny poniedziałek). Epik REZ-100 wymaga, by licznik API i raport tygodniowy pokazywały to samo. Samo wdrożenie REZ-101 według planu rozjedzie API i raport.

---

## 1. rezerwo-app

| Plik | Symbol | Skutek zmiany | Status |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.List` | Tu powstaje licznik. Dziś `List` nie ma `TimeProvider` ani danych o strefie. `RoomRow` (typ `file sealed record`) nie zawiera `time_zone`, a zapytanie nie łączy tabeli `offices`. Trzeba dodać `TimeProvider`, join z `offices` i granice tygodnia liczone osobno dla biura. | USTALENIE |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.Availability` | Używa `FinanceWeek.LocalDay` i `FinanceWeek.FollowingMidnightUtc` do granic **dnia** (północ do północy). Plan (krok 2) chce użyć `FinanceWeek.LocalDay` dla tygodnia. Nie wiadomo, czy ta metoda ma w ogóle semantykę tygodnia lub przesunięcia 06:00. Jeśli zwraca dzień lokalny, to krok 2 planu nie wyznaczy poniedziałku 06:00. | USTALENIE (użycie w kodzie). Semantyka DLL: PRZYPUSZCZENIE |
| `api/lib/Rezerwo.Finance.Weeks.dll` (referencja w `Rezerwo.Api.csproj`) | `FinanceWeek.LocalDay`, `FinanceWeek.FollowingMidnightUtc` | DLL bez źródeł. Nie dekompilowałem go. Nazwa `FollowingMidnightUtc` sugeruje północ, nie 06:00. Plan (sprzeczność 3) sam nakazuje zweryfikować to testem. Zmiany DLL są poza zakresem. Bezpieczniejsze: wyznaczyć granice w kodzie aplikacji z `TimeZoneInfo` (poniedziałek 06:00 lokalnie, potem UTC). | Istnienie i użycie: USTALENIE. Zachowanie: PRZYPUSZCZENIE |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `Availability` (efekt uboczny) | Jeśli ktoś „naprawi” `FinanceWeek` albo wspólny helper pod 06:00, zmieni się też odpowiedź dostępności. Plan wprost zakazuje zmian odpowiedzi dostępności. Granic tygodnia nie należy wprowadzać przez zmianę wspólnego helpera. | PRZYPUSZCZENIE |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | `Room` | Dodanie `weekly_booking_count` zmienia kontrakt `GET /rooms`. Wg `definicje.md` nazwa powinna brzmieć `bookings_in_week` (sprzeczność 2 w planie). Wybór nazwy wpływa na e2e i raport. | USTALENIE |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `OccupancyWindow.ForOffice` | Liczy tydzień od poniedziałku 00:00. Jedyne użycie to test `OccupancyWindowTests`; kontrolery go nie wywołują (grep po `api`). Zmiana nie wpływa na działanie systemu. Ryzyko: przyszły autor użyje go „bo już istnieje” i da tydzień 00:00. | USTALENIE (brak użyć produkcyjnych). Ryzyko: PRZYPUSZCZENIE |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs` | `Office_local_midnight_rotates_the_bucket` | Zakodowana północ (23:00Z = poniedziałek 00:00 Warszawa). Zmieni się tylko wtedy, gdy ktoś zmodyfikuje `OccupancyWindow`. Przy planie obecnym pozostaje zielony. Nie dostosowywać go, by ukryć rozbieżność. | USTALENIE |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs` | `ApiFactory.Clock` (`FakeTimeProvider`, start `2026-12-01T09:00:00Z`) | Domyślny zegar to wtorek 2026-12-01. Nowe testy mają ustawić czas przez `Clock.AdjustTime` na chwilę wcześniejszą niż domyślna, co plan opisuje w kryteriach. Zegar wstrzykiwany jako `TimeProvider` (zgodne z `api/AGENTS.md`). | USTALENIE |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs` | testy `/rooms?officeId=2` | Odczytują pola przez `GetProperty`; dodatkowe pole ich nie psuje. Dane sal (Tejo itd.) pochodzą z seed/migracji, których nie czytałem. | USTALENIE (kod testu). Pełen wpływ seeda: PRZYPUSZCZENIE |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `ISOWeek.GetWeekOfYear` | Klucz eksportu rozliczeń używa tygodnia ISO (poniedziałek 00:00 po dacie). Nie jest powiązany z licznikiem, ale to trzeci, niezależny „tydzień”. Poza zakresem (Billing wymaga osobnych testów). Nie zmieniać. | USTALENIE |
| `web/apps/admin/components/occupancy-caption.ts` | `occupancyCaption` | Podpis zakresu tygodnia pn–nd po dacie (UTC, bez godziny, bez strefy). Nigdzie nieimportowany (grep). Gdyby UI pokazał licznik z tym podpisem, podpis sugerowałby 00:00, a licznik liczyłby od 06:00. UI jest poza zakresem REZ-101. | USTALENIE (kod, brak użyć). Wpływ na przyszły UI: PRZYPUSZCZENIE |
| `web/packages/api-client/src/index.ts` | typ `ApiRoom`, `mapRoom`, `getRooms` | Typ nie zna nowego pola, `mapRoom` je zignoruje. Dodatkowe pole nie psuje działania. Wyświetlenie licznika to osobne zadanie (poza zakresem). Nie sprawdzałem dokładnej treści `mapRoom`. | USTALENIE (typ). Treść `mapRoom`: PRZYPUSZCZENIE |

## 2. rezerwo-e2e

| Plik | Symbol | Skutek zmiany | Status |
|---|---|---|---|
| `tests/api-rooms.spec.ts` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | Asercja `Object.keys(room).sort()` na dokładnej liście 7 pól. Dodanie `weekly_booking_count` (lub `bookings_in_week`) **zepsuje ten test**. To zależy od pola, nie od godziny 06:00. Projekt `api` jest uruchamiany tylko gdy ustawiono `REZERWO_API_URL`, więc bez niej awaria się nie ujawni. Wymaga zaktualizowania listy pól w repo e2e, osobno od kodu aplikacji. `rezerwo-e2e/AGENTS.md` zabrania domenowych zmian tam, ale aktualizacja kontraktu testu jest zmianą testową. | USTALENIE |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | Fixture: `2026-12-13T23:00:00Z` (poniedziałek 00:00 Warszawa), `bookings_in_week: 1`, dwie rezerwacje po obu stronach granicy 00:00 (`22:59:59Z`, `23:00:00Z`). Zakłada tydzień od 00:00 i nazwę `bookings_in_week`. Przy regule 06:00 oczekiwana wartość przy takich danych byłaby inna (patrz niżej). Żaden spec go nie importuje (grep), więc dziś nic nie zawodzi. | USTALENIE (zawartość, brak importów). Przyszła rola jako wzorzec: PRZYPUSZCZENIE |
| `tests/fixtures/dashboard-calendar.ts` | `dashboardCalendar.firstDayOfWeek: 1` | Poniedziałek jako pierwszy dzień. Godzina 06:00 tego nie zmienia. Nieimportowany. Bez wpływu. | USTALENIE |
| `tests/fixtures/finance-csv.ts` | `fileName: "occupancy-2026-12-07.csv"` | Nazwa pliku wg poniedziałku 2026-12-07; dzień się nie zmienia. Treści CSV nie analizowałem w całości (tylko grep po „occupancy”). Eksporty są poza zakresem. | USTALENIE (nazwa). Reszta: PRZYPUSZCZENIE |
| `tests/admin-rooms.spec.ts` | test „pokazuje sale biura…” | Sprawdza nagłówki tabeli (`Sala`, `Pojemność`, `Stawka`, `Wyposażenie`). Bez zmian UI pozostaje zielony. Dodanie kolumny licznika w UI (poza zakresem) wymagałoby zmiany. | USTALENIE |
| `tests/booking.spec.ts` | — | W grepie nie ma odniesień do tygodnia ani licznika. | USTALENIE (grep). Pełna treść: nie czytałem |

Wniosek e2e: godzina początku tygodnia nie wpływa na żaden uruchamiany test e2e. Wpływa dodanie pola do `/rooms` (pękający test kontraktu pól).

## 3. rezerwo-reports

| Plik | Symbol | Skutek zmiany | Status |
|---|---|---|---|
| `definicje.md` | sekcje „Week”, „Bookings in a week”, „Field name in other systems” | Źródło prawdy dla raportu: poniedziałek 00:00 do końca niedzieli oraz nazwa `bookings_in_week`. Sprzeczne z regułą 06:00 i z nazwą `weekly_booking_count`. Zmiana reguły wymaga aktualizacji tego dokumentu (decyzja właściciela definicji; plan jej nie rozstrzyga). | USTALENIE |
| `raport_tygodniowy.py` | `_week_bounds` | Liczy `datetime.combine(monday, time.min, tzinfo=zone)` i następny poniedziałek 00:00. Przy regule 06:00 granice trzeba przesunąć o 6 h w czasie lokalnym, a nie w UTC (DST). | USTALENIE |
| `raport_tygodniowy.py` | `rows_for_report` | Wybiera `local_day = requested_day or now_utc.astimezone(zone).date()`, a tydzień z `local_day`. Przy 06:00 sama **data** nie wystarcza: w poniedziałek przed 06:00 bieżącym tygodniem jest jeszcze poprzedni. Dotyczy trybu bez `--tydzien`. Z `--tydzien` (dowolny dzień tygodnia) sens zależy od interpretacji, nie ma jednoznacznej reguły dla poniedziałku przed 06:00. | USTALENIE (mechanizm). Interpretacja trybu `--tydzien`: PRZYPUSZCZENIE |
| `raport_tygodniowy.py` | `rows_as_json`, `print_report` | Nazwa pola `bookings_in_week` pozostaje. Jeśli API przyjmie `weekly_booking_count`, JSON raportu i API będą nazywać metrykę inaczej, wbrew `definicje.md`. | USTALENIE |
| `tests/test_raport.py` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Asercja wprost kodująca 00:00: o 00:30 w poniedziałek raport pokazuje już nowy tydzień. Przy 06:00 test oczekiwałby starego tygodnia, więc **zostałby zmieniony lub odwrócony**. Zmiana definicji wymaga świadomej aktualizacji testu, nie ukrywania regresji. | USTALENIE |
| `tests/test_raport.py` | `test_boundary_and_dst_week_end_are_local_boundaries` | Dane brzegowe: `2026-12-13T22:59:59Z` / `23:00:00Z` (niedziela 23:59:59 / poniedziałek 00:00 Warszawa) i zmiana czasu `2026-03-29T21:59:59Z` / `22:00:00Z`. Przy 06:00 granice przesuwają się (odpowiednio na `2026-12-14T04:59:59Z`/`05:00:00Z` w grudniu, czyli 06:00 CET = 05:00Z), a DST tydzień ma 167 lub 169 h. Test do przepisania. | USTALENIE (kod testu). Wartości po przesunięciu to moje wyliczenie, nie sprawdzone uruchomieniem |
| `tests/test_raport.py` | `test_report_uses_starts_not_created_at`, `test_cancelled_...`, `test_json_export_uses_bookings_in_week`, `test_report_without_active_rooms_prints_headers` | Używają rezerwacji w środku tygodnia (np. środa 09:00Z) lub pustych danych. Godzina granicy ich nie dotyka. Należy dalej przechodzić. Nie uruchamiałem `pytest`. | USTALENIE (analiza kodu). Wynik uruchomienia: nieznany |
| `sql/office_utilization.sql` | `date_trunc('week', starts_at_utc AT TIME ZONE office_time_zone)` | `date_trunc('week')` zawsze obcina do poniedziałku 00:00 (dialekt PostgreSQL, tabela `booking_fact`, których nie ma w schemacie SQLite wg `rezerwo-reports/AGENTS.md`). Grupuje rezerwacje poniedziałkowe 00:00–06:00 do nowego tygodnia, w przeciwieństwie do reguły 06:00. Nie wiadomo, kto i gdzie to wykonuje. | USTALENIE (kod SQL). Kto z tego korzysta i czy jest wpięte w raport: PRZYPUSZCZENIE |
| `exports/rolling_activity.py` | `last_week_activity` | Okno kroczące 7 dni od `now`, bez pojęcia „początek tygodnia”. Zmiana nie dotyczy. | USTALENIE |
| `README.md` | opis `--tydzien`, „today's local date for each office” | Opis oparty na dacie lokalnej; wymaga aktualizacji, jeśli semantyka się zmieni. | USTALENIE |

---

## Ustalenia na przecięciu repo (sprzeczności)

1. **06:00 vs 00:00** (USTALENIE): API (wg planu) liczy od 06:00, raport i `definicje.md` od 00:00. Różnią się rezerwacje z okna pn 00:00–06:00 (w obu końcach tygodnia). Plan zauważa, że nie rozstrzygnięto, która reguła jest wiążąca dla raportu.
2. **Nazwa pola** (USTALENIE): plan: `weekly_booking_count`. `definicje.md`, raport JSON i fixture e2e: `bookings_in_week`.
3. **Pewność reguły 06:00** (PRZYPUSZCZENIE): znam ją wyłącznie z cytatu w planie (źródło OpenWiki), sam nie czytałem OpenWiki w tej sesji.

## Przypuszczenia do zweryfikowania (nie ustalenia)

- `FinanceWeek.LocalDay` nie zwraca poniedziałku 06:00. Test lub dekompilacja ją potwierdzi lub obali (zgodnie ze sprzecznością 3 w planie). Dekompilacja DLL jest poza tym, o co poproszono, więc jej nie wykonałem.
- `sql/office_utilization.sql` jest nieużywany lub działa w osobnej hurtowni.
- Fixture e2e `occupancy-response.ts` i `occupancyCaption` są martwym kodem lub przygotowaniem pod przyszłe zadania UI; w kodzie nie ma importów.
- Seed bazy (liczba sal, rezerwacje) może wpływać na liczniki w testach HTTP. Nie czytałem seeda ani migracji.

## Czego nie sprawdziłem

- Uruchomienia testów (`./check.sh api`, `pytest`, `npm test`): brak.
- `web/**` poza wskazanymi plikami, migracji i seeda SQL, pozostałych kontrolerów.
- Treści `finance-csv.ts` poza nazwą pliku.
