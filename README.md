# Locus — Student Housing Discovery (Project #4)

**Course assignment:** Project #4 — Finalization, Testing and Documentation
**Group number:** [ENTER GROUP NUMBER]
**Group members:**

| Name | Student ID |
|---|---|
| Muhammed Ali Çelebi | 22SOFT1010 |
| Ahmet Eren Kara | 22SOFT1009 |

Locus helps university students and young professionals find rental housing in Istanbul. Listings are ranked by a personal **match score** that combines the user's lifestyle answers, the character of the neighbourhood (quiet or social), the commute to their target (a campus or any place they search on the map) and the real monthly cost (rent + dues + utilities + transport). There is **one account type**: every user can search for a home *and* publish photo listings. Tenants leave weighted reviews and opinions about the landlord, which build each landlord's trust profile.

All external services used are **free** and need no payment method (see section 2).

---

## 1. Implemented functionality

### One account, two workflows
Register once (`/kayit`) and log in from a single login screen (`/giris`). The same account can search for homes, take the lifestyle analysis, save favorites, write reviews **and** publish listings. The profile page (`/profil/{id}`) shows the user's listings, the reviews and landlord opinions they received, and — on your own profile — your favorites.

### Workflow 1 — Find a home
1. **Lifestyle analysis (Persona Quiz).** Home environment (quiet / social / just a place to stay), sleep schedule, transport mode, daylight sensitivity and the **target location**: one of the campuses or **any place searched by name** (school, office, neighbourhood). Saved as JSON in `Users.QuizAnswersJson`.
2. **Explore** (`/`). A single **free-text search box** understands phrases such as `Kadıköy 2+1 eşyalı balkonlu 30 bin altı`, `Üsküdar Altunizade 1+1`, `stüdyo fiber metroya yakın`, `sessiz 3+1 site içinde`. The parts it understood are shown as chips (district, rooms, price, features, free words) and can be removed with one click. A **district (ilçe) list**, max rent / max commute sliders and sorting are also available. Results and map markers update via **Fetch API → JSON**.
3. **Target search on the map.** Type a place name in the box on the map (e.g. *Kadıköy iskele*, *Marmara Üniversitesi Göztepe*); the selected place becomes the target for commute times, transit routes and the match score.
4. **Personal recommendations ("Sana Özel Öneriler").** After every search, the best 3 listings for the user's criteria are picked and explained (neighbourhood character vs. preference, commute, cost vs. average, personal criteria, landlord rating, one caution). Optionally the same candidates can be sent to Google Gemini (free tier) to write the explanations.
5. **Listing detail.** Photo gallery filterable by room (living room, bedroom, kitchen, bathroom, toilet…), neighbourhood character, specs (district, neighbourhood, bathroom and separate WC count…), commute matrix, monthly cost chart, **public transport alternatives**, **daylight simulator**, Risk & Opportunity detector, reviews.
6. **Public transport alternatives.** Like ride/transit apps: bus (İETT), metro, Marmaray, ferry and minibus connections with line numbers, transfers, departure/arrival times, walking parts, number of stops and estimated İstanbulkart fare; the selected route is drawn on the map. "Now" or "weekday 08:00".
7. **Daylight & facade simulator.** Real sun position (NOAA algorithm) for the listing's coordinates; season (today / winter / spring / summer), hour slider and day animation; shading by the building across the street (estimated from neighbourhood density, adjustable); direct-sun hours per season and an evaluation for needs: winter heating, plants, study desk glare, morning sleep, summer heat, drying laundry — the needs that matter for the user's profile are highlighted.
8. **Favorites** (Ajax) and **reviews**: 4 star categories, a comment about the home and an optional **opinion about the landlord** — no minimum length, the comment can even be left empty. Users cannot review their own listing. The landlord opinions are collected in a separate section on the landlord's profile.

### Workflow 2 — Publish and manage listings (full CRUD)
1. **Create a listing** (`/Property/Create`): district + neighbourhood (auto-filled from the map), address search on the map, contact phone, Sahibinden-style specs including **bathroom and separate toilet (WC) count**.
2. **Photos:** select or drag & drop up to 20 photos; they are **resized in the browser** (≤ 1600 px JPEG) before upload. Each photo gets a room label (Salon, Yatak Odası, Mutfak, Banyo, Tuvalet (WC), Balkon…) and an optional caption; one is marked as the **cover** (⭐), order can be changed. The server validates type, size and file signature, stores files under `App_Data/uploads` and records them in `PropertyPhotos`.
3. **Read:** the listing appears in Explore (cover photo on the card) and on the profile.
4. **Update:** *Edit* opens the same form with existing photos (relabel, reorder, delete, add, change cover).
5. **Unpublish / republish** (Ajax, `IsActive`) and **delete** (Ajax; listings with reviews are protected → `409 Conflict`; photo folder is removed).
6. The neighbourhood's quiet / social / transit scores are **assigned automatically from the location** by the Locus neighbourhood map — they are not asked from the owner.

### Asynchronous communication (Fetch API + JSON)
| Endpoint | Purpose |
|---|---|
| `GET /Property/FilterProperties` | Free-text + district search, scored and sorted listings, understood chips, recommendations |
| `GET /Property/Recommend` | Recommendations explained by Gemini (if a key is configured) |
| `GET /Geo/Search` | Place search by name (Photon / OpenStreetMap) |
| `GET /Property/GetTransitRoutes`, `GET /Property/TransitStatus` | Public transport alternatives / state of the local transit data |
| `GET /Property/GetReviews`, `POST /Property/AddReview`, `POST /Property/DeleteReview` | Reviews |
| `POST /Property/ToggleFavorite` | Favorites |
| `GET /Property/GetAiAnalysis` | Risk & Opportunity analysis |
| `POST /Account/SaveQuiz` | Save lifestyle answers and target |
| `POST /Property/SetActive`, `POST /Property/Delete` | Listing management |

### Validation and error handling
- **Client side:** jQuery Validation on Register, Login and Listing forms; photo type and count checks; star ratings required in the review form.
- **Server side:** DataAnnotations and `IValidatableObject` (net m² ≤ gross m², floor ≤ total floors, district must be an Istanbul district, valid contact phone, max 20 photos, complex name when in a complex, select-list values only). Photo uploads are checked by extension, content type, size and **file signature**.
- **Database constraints:** `CHECK`, `UNIQUE`, `FOREIGN KEY`, one review per user per listing, at most one cover photo per listing (filtered unique index).
- **Authorization:** ownership checks — a user can only edit/delete their own listings and reviews and cannot review their own listing. Anti-forgery tokens on all POST requests.
- **Security hardening (Project #4):** passwords are hashed (ASP.NET Core `PasswordHasher`, PBKDF2); user input always reaches SQL Server as command parameters (never concatenated into SQL); Razor and `System.Text.Json` encode all output (XSS); login and register are **rate limited** (10 attempts / 5 min per IP → HTTP 429, configurable under `Security`); every response carries `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy` and `Permissions-Policy`; login only redirects to local URLs (no open redirect); the same message is shown for a wrong password and an unknown e-mail; HTTPS + HSTS outside Development.
- **Errors:** `ErrorController` returns JSON to Ajax requests and a friendly page to normal requests. External services (Photon, Transitous, Gemini, İBB) failing never breaks a page: the UI shows a message and falls back (e.g. rule-based recommendations, estimated commute).

---

## 2. Free services and how they are used

| Need | Service | Cost | Notes |
|---|---|---|---|
| Map tiles | OpenStreetMap | Free | Attribution shown on maps |
| Place search by name | [Photon](https://photon.komoot.io) (OpenStreetMap) | Free, no key | Called through `/Geo/Search`, cached 1 day, 350 ms debounce |
| Reverse geocoding on the listing form | Nominatim (OpenStreetMap) | Free, no key | Fills address, district, neighbourhood |
| Bus + metro + ferry timetables | **İBB Open Data Portal** GTFS (`iett-gtfs-verisi`, `public-transport-gtfs-data`) | Free, open licence | Downloaded automatically, routed **locally** by Locus (RAPTOR algorithm) |
| Extra transit routes | [Transitous](https://transitous.org) | Free for open-source, non-commercial projects | Optional, merged with local results |
| AI explanations (optional) | Google Gemini API free tier | Free with an AI Studio key **without a billing account** | Without a key the built-in rule engine is used — no cost at all |
| Neighbourhood character | Locus neighbourhood map (`Services/VibeMap.cs`) | — | Hand-curated quiet/social/transit scores for ~65 Istanbul neighbourhoods + all 39 districts |

**Neighbourhood character examples:** Kadıköy (Çarşı, Moda, Bahariye, Yeldeğirmeni, Caddebostan…) → social & lively; Üsküdar centre and coast (Meydan/İskele, Salacak, Kuzguncuk, Beylerbeyi, Çengelköy) → social & lively; Altunizade, Kısıklı, Burhaniye, Çamlıca → quiet. Values are approximate and can be edited in `VibeMap.cs`.

### How the local transit router works
`GtfsHostedService` runs in the background at start-up: it downloads the İBB GTFS datasets through the CKAN API into `App_Data/gtfs/` (only if missing or older than 14 days), then `GtfsRouter` loads stops, lines, trips and stop times into memory, builds route patterns and walking transfers (≤ 400 m) and answers queries with the **RAPTOR** algorithm (up to 3 transfers, several departure times → a list of alternatives). Missing intermediate times are interpolated by distance. If the timetable's validity period has expired, the router uses the timetable of the same weekday and shows a warning. While data is loading, results come from Transitous only. You can also put GTFS files (`stops`, `routes`, `trips`, `stop_times`, `calendar`, … as `.txt` or `.csv`) into `App_Data/gtfs/<dataset>/` manually.

---

## 3. Technologies
- **Backend:** C# / ASP.NET Core MVC (.NET 10), cookie authentication, `PasswordHasher`, `BackgroundService`, `IMemoryCache`, typed `HttpClient`s
- **Database:** Microsoft SQL Server with ADO.NET (`Microsoft.Data.SqlClient`): parameterized SQL, stored procedure `sp_FilterProperties` (price, rooms, district), sequence `ListingNumberSeq`
- **Frontend:** Razor views, HTML5/CSS3, vanilla JavaScript (Fetch API, Canvas, DataTransfer), Leaflet + OpenStreetMap, Chart.js, jQuery Validation
- **NuGet packages:** `Microsoft.Data.SqlClient`, `Newtonsoft.Json`

---

## 4. Installation and running

### Requirements
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- SQL Server 2016 SP1 or newer, and SSMS or Azure Data Studio
- Internet connection (map tiles, place search, first download of transit data ~ a few hundred MB)

### Step 1 — Create the database
Run **`LocusDb.sql`** once (SSMS: open and F5; command line: `sqlcmd -S localhost -E -f 65001 -i LocusDb.sql`). It creates the tables (`Users`, `Properties`, `PropertyPhotos`, `PropertyReviews`, `Favorites`), constraints, stored procedure, sequence and sample data. **Running it again resets all data.** If you already have a database from an earlier version you do not have to reset it: on start-up the app checks the schema and **upgrades it automatically without deleting data** (new columns, photo table, stored procedure; see `Services/DbHealth.cs` and the log line `Veritabanı şeması güncellendi`). If the upgrade is not possible (e.g. no ALTER permission), a red banner at the top of every page tells you to run `LocusDb.sql`.

The script also turns off `AUTO_CLOSE` (on by default in SQL Express), which otherwise closes an idle database and causes occasional connection time-outs. The app uses a connection time-out of at least 15 s and retries opening a connection on transient errors.

### Step 2 — Configuration
Connection string as before (`appsettings.json` or user-secrets):
```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost\SQLEXPRESS;Database=LocusDb;Trusted_Connection=True;TrustServerCertificate=True;"
```
Contact info for the free OpenStreetMap / Transitous services (their usage policies ask for it; ASCII only):
```bash
dotnet user-secrets set "Transit:UserAgent" "Locus/1.0 (student project; contact: you@example.com)"
dotnet user-secrets set "Geo:UserAgent" "Locus/1.0 (student project; contact: you@example.com)"
```
**Optional — AI explanations with Gemini (free):** create a key at Google AI Studio *without enabling billing*, then
```bash
dotnet user-secrets set "Ai:GeminiApiKey" "<your-key>"
```
Without a key the "✨ Yapay zekâ ile yorumlat" button is hidden and the built-in recommender is used.

Other settings (`appsettings.json`): `Transit:Gtfs` (enable/disable local router, datasets, refresh days), `Transit:UseTransitous`, `Uploads:Root` (photo folder), `Ai:GeminiModel`.

### Step 3 — Run
```bash
cd Locus
dotnet run --launch-profile http
```
Open **http://localhost:5018**. On the first run the transit data is downloaded and loaded in the background (watch the log: `GTFS ağı yüklendi: … durak, … hat`); the site works meanwhile. Uploaded photos are stored in `App_Data/uploads/` (excluded from git).

### Step 4 — Run the tests
The solution contains an xUnit test project (`Locus.Tests/`) with **unit tests** (no database needed) and **integration tests** (the real app in memory via `WebApplicationFactory`, using the `LocusDb` database from Step 1; nothing is written permanently).
```powershell
cd Locus
.\run-tests.ps1          # unit + integration (SQL Server must be running)
.\run-tests.ps1 -Unit    # unit tests only
```
On Linux/macOS: `./run-tests.sh` (or `./run-tests.sh --unit`). Without the script: `dotnet test Locus.Tests/Locus.Tests.csproj`.
Results are written to `TestResults/test-results.trx` and a readable `TestResults/summary.md`. To use a different database for the integration tests set the environment variable `LOCUS_TEST_CONNECTION` to its connection string.

**UI tests (optional):** `Locus.Tests/UI` contains Playwright scripts that drive the Explore page and the listing form in headless Chrome against a mocked API (search, filters, recommendations, detail, daylight simulator, transit, reviews, photo manager, scrolling, client-side XSS). Requires Python 3 and Node.js:
```bash
cd Locus.Tests/UI
python prepare.py
npm install playwright && npx playwright install chromium
node run-ui-tests.js      # writes ui-results.txt
```
The full test plan and the test report are in the project's test documentation.

---

## 5. Sample accounts
All sample accounts use the demo password **`Locus123!`** (test accounts created by `LocusDb.sql`). Every account can both search and publish listings.

| Has listings | Searching for a home |
|---|---|
| `mehmet.yilmaz@locus.test`, `ayse.demir@locus.test`, `can.kaya@locus.test`, `zeynep.arslan@locus.test` | `deniz.ozturk@locus.test`, `ece.sahin@locus.test`, `burak.aydin@locus.test`, `selin.koc@locus.test`, `emre.celik@locus.test` |

Sample listings have no photos (cards show a placeholder); create or edit a listing to try the photo features.

---

## 6. Project structure
| Path | Content |
|---|---|
| `Controllers/PropertyController.cs` | Explore, search, recommendations, transit, reviews, favorites, create / edit / unpublish / delete listing with photos |
| `Controllers/AccountController.cs` | Register, login, logout, e-mail confirmation, lifestyle analysis |
| `Controllers/LandlordController.cs` | Unified user profile (`/profil/{id}`) with listings, received reviews and favorites |
| `Controllers/GeoController.cs` | Place search proxy |
| `Controllers/ErrorController.cs` | Central error handling |
| `Models/` | Entities (`Property`, `PropertyPhoto`, `AppUser`, `PropertyReview`, `UserProfile`) and form/view models |
| `Services/SearchQuery.cs` | Free-text search parser (districts, rooms, price, features, words) |
| `Services/VibeMap.cs` | Istanbul neighbourhood character map |
| `Services/RecommendationService.cs` | Personal recommendations (rules + optional Gemini) |
| `Services/LocusScoring.cs`, `PropertyAnalyzer.cs` | Commute, cost, match score; risk & opportunity analysis |
| `Services/PhotoService.cs` | Photo validation, storage, cover |
| `Services/GeoService.cs` | Photon place search |
| `Services/TransitService.cs` | Transit alternatives (local router + Transitous, merged and cached) |
| `Services/Gtfs/` | GTFS download (`GtfsFiles.cs`), RAPTOR router (`GtfsRouter.cs`), background loader (`GtfsHostedService.cs`) |
| `Services/*Repository.cs`, `LocusDb.cs` | Data access |
| `wwwroot/js/locus.js` | Explore page: map, search, recommendations, detail, gallery, transit, daylight simulator, reviews |
| `wwwroot/js/listing-form.js` | Listing form: map, address search, photo manager |
| `wwwroot/js/geo-search.js` | Reusable place search autocomplete |
| `wwwroot/js/landlord.js` | Listing management on the profile |
| `LocusDb.sql` | Database schema and sample data |
| `Locus.Tests/` | xUnit unit + integration tests, Playwright UI tests (`UI/`), `run-tests.ps1` / `run-tests.sh` |

---

## 7. Database design
| Table | Purpose |
|---|---|
| `Users` | All users (single account type; hashed password, quiz answers + target as JSON, e-mail confirmation) |
| `Properties` | Listings (**principal entity — full CRUD**), with `District`, `Neighborhood`, `ToiletCount`; linked to `Users` via `LandlordId` |
| `PropertyPhotos` | Listing photos: file name, room label, caption, cover flag (one per listing), order; `ON DELETE CASCADE` |
| `PropertyReviews` | 4-category reviews with an optional comment and landlord opinion, one per user per listing |
| `Favorites` | User ↔ listing favorites (`ON DELETE CASCADE`) |

---

## 8. Known limitations
- Transit accuracy depends on the İBB open timetables; when their validity period has expired, the same weekday's schedule is used and a warning is shown. Walking times are estimated from distance (×1.25 detour).
- Fares are estimates (one full İstanbulkart fare per boarding, no transfer discount).
- Neighbourhood character values are a hand-curated approximation.
- E-mails are logged instead of sent.

---

## 9. Contribution summary
The work was divided by workflow, and each member built their workflow end to end (database → backend → frontend).

**Muhammed Ali Çelebi — Tenant / student workflow**
- Registration, login, logout and cookie / role-based authorization (`AccountController`, `AuthExtensions`)
- Lifestyle analysis (Persona Quiz) pages and saving the answers as JSON
- Explore page: Ajax filtering and sorting (`FilterProperties`, `sp_FilterProperties`), map and listing cards (`locus.js`)
- Match score, commute and monthly cost calculations (`LocusScoring`)
- Listing detail panel, cost chart, daylight simulator and the Risk & Opportunity analysis (`PropertyAnalyzer`)
- Reviews (add / list / delete) and favorites, with their repositories and Ajax calls
- Tables `Users`, `PropertyReviews`, `Favorites` and their sample data

**Ahmet Eren Kara — Landlord workflow**
- Landlord registration rules (required phone number, validation)
- Create-listing form with map location picker and server- and client-side validation
- Edit, unpublish/republish and delete listing (`PropertyController`, `PropertyRepository`, `landlord.js`), including ownership checks
- Landlord profile page: weighted review score, active and past listings, management actions
- `Properties` table, constraints, listing-number sequence and sample listings (`LocusDb.sql`)
- Central error handling (`ErrorController`, error page) and project documentation

**Together:** carrying the Project #2 design over to the Razor layout, code review, testing both workflows, and the README.
