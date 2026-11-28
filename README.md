# Storefront

Serve you application or program the easy way.

Get the same than app store while distributing it yourself from your own server or infrastructure.

# Features
* Offer your users a know UX to download your app
* App variants for handling different compilation targets
    * CPU architectures (Mac, Windows, Android)
    * Screen densities (Android)
    * Language (Android)
* Comment section to get user feedback
* Obtain download metrics (future)
* Accept user donations (future)

# Running locally

## With Aspire (recommended)

`Storefront.AppHost` is a [.NET Aspire](https://aspire.dev) AppHost that starts the whole stack with one
command:

| Resource | What it is | Where |
| --- | --- | --- |
| `postgres` | PostgreSQL in a container, with a data volume, plus pgweb to run SQL in the browser | linked from the dashboard |
| `s3` | [RustFS](https://github.com/rustfs/rustfs), an S3-compatible store, with a data volume | API on http://localhost:9000, console on http://localhost:9001 |
| `s3-setup` | One-off AWS CLI container that creates the `application` bucket and makes `*/listing/*` (icons) publicly readable | runs and exits |
| `storefront` | This web app and API, with migrations applied on startup | http://localhost:5000 |
| `portal` | The Angular developer portal, run with `ng serve` (hot reload) | http://localhost:4200 |

### Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
* Docker Desktop, or another Docker-compatible runtime such as Podman
* Node.js 20.19 or newer (for the portal)
* A checkout of [storefront-developer-portal](https://github.com/SaulNunez/storefront-developer-portal)
  **next to** this repository:

  ```
  some-folder/
    Storefront/
    storefront-developer-portal/
  ```

  If it lives elsewhere, point the AppHost at it:
  `dotnet user-secrets set "Portal:Path" "/path/to/storefront-developer-portal" --project Storefront.AppHost`.
  Without a portal checkout the AppHost starts everything else and logs that it skipped the portal.

### Run

```bash
dotnet run --project Storefront.AppHost
```

Or set `Storefront.AppHost` as the startup project and press F5 in Visual Studio or Rider. The console
prints the dashboard URL with a login token; the dashboard shows every resource's state, console logs,
structured logs, traces and metrics. The first run takes a few minutes while images are pulled and the
portal's `npm install` runs.

What you get:

* **Same origin, as in production.** Open the portal at http://localhost:4200. `ng serve` proxies `/api`,
  `/Identity` and the backend's static files to the API on port 5000 (the portal's `proxy.conf.json`),
  so the Identity cookie and API calls behave as they do when both are served from one host. The store
  itself is at http://localhost:5000.
* **Hot reload on both sides.** Angular rebuilds on save as usual. For the API, restart the `storefront`
  resource from the dashboard after a change, or attach the debugger by launching the AppHost from
  your IDE.
* **No configuration.** The AppHost injects the connection string, the S3 keys, the S3 endpoint
  (`S3:ServiceUrl`) and the public bucket URL (`S3:PublicUrl`), and sets `Database:MigrateOnStartup` so the
  schema is created and kept up to date.
* **Data survives restarts.** Postgres and RustFS keep their data in Docker volumes. The Postgres password
  and the S3 secret key are generated on the first run and stored in the AppHost's user secrets. To start
  from scratch, stop the AppHost and remove the volumes: `storefront-s3-data` and the one named
  `storefront.apphost-<hash>-postgres-data`.

Ports 4200, 5000, 9000 and 9001 must be free. 9000 is fixed because icon URLs, which include it, are
saved in the database.

To publish applications you still need the `Developer` role (see below). Open pgweb from the dashboard's
`postgres` resource and run the SQL there.

## Without Aspire

Run the backend on its own and start PostgreSQL and S3 yourself.

### Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
* PostgreSQL 14 or newer
* The EF Core CLI: `dotnet tool install --global dotnet-ef --version 10.0.12`
* Optional: an S3-compatible bucket, only needed for icon uploads

### 1. Start PostgreSQL

`appsettings.Development.json` expects a local database named `storefront`, owned by a
`storefront` user with password `storefront`. The quickest way is Docker:

```bash
docker run -d --name storefront-db -p 5432:5432 \
  -e POSTGRES_USER=storefront -e POSTGRES_PASSWORD=storefront -e POSTGRES_DB=storefront \
  postgres:16
```

Or, on an existing PostgreSQL install:

```sql
CREATE ROLE storefront LOGIN PASSWORD 'storefront' CREATEDB;
```

To point at a different database, override the connection string with user secrets
instead of editing the settings file:

```bash
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=...;Database=...;Username=...;Password=..."
```

### 2. Create the schema

```bash
dotnet ef database update
```

This applies the migrations in `Migrations/`, which create the Identity tables, the
application tables, the PostgreSQL enum types, and the 22 seeded app categories.

### 3. Configure object storage (optional)

The app starts without S3 credentials, but uploading an app icon fails until they are set.
Keep them out of source control with user secrets:

```bash
dotnet user-secrets set "S3:KeyId" "<access key id>"
dotnet user-secrets set "S3:SecretKey" "<secret key>"
dotnet user-secrets set "S3:Region" "UsEast1"   # an AmazonS3Region name
# For an S3-compatible store other than AWS, also set its URL (path-style addressing is used):
dotnet user-secrets set "S3:ServiceUrl" "http://localhost:9000"
```

### 4. Run

```bash
dotnet run
```

Then open the URL printed in the console.

Submitting an application requires the `Administrator` or `Developer` role, and nothing
assigns roles yet. After registering an account, add the role by hand:

```sql
INSERT INTO "AspNetRoles" ("Id", "Name", "NormalizedName")
VALUES (gen_random_uuid()::text, 'Developer', 'DEVELOPER');

INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
SELECT u."Id", r."Id" FROM "AspNetUsers" u, "AspNetRoles" r
WHERE u."NormalizedEmail" = upper('you@example.com') AND r."Name" = 'Developer';
```

Registration requires a confirmed email, and no email sender is configured. In
Development, the Identity UI shows a confirmation link on the page after you register.

## Changing the data model

After editing an entity or `StorefrontDbContext`, add a migration and apply it:

```bash
dotnet ef migrations add <DescriptiveName>
dotnet ef database update
```
