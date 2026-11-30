# CLAUDE.md

Guidance for AI assistants working in this repository.

## What this project is

**Storefront** is an ASP.NET Core 10 MVC web application for self-hosted app
distribution: developers publish an application, attach per-platform *releases*,
and each release carries one or more *variants* (per CPU architecture, Android
screen density, language, min OS version). End users browse a store-like UI and
download the variant that matches their machine.

The web app is a single project, `Storefront.csproj`, in `Storefront.sln` alongside the
tests and the Aspire projects for local development.
Root namespace: `Storefront`. Target framework: `net10.0`, with
`Nullable` and `ImplicitUsings` enabled.

## Tech stack

| Concern | Choice |
| --- | --- |
| Web framework | ASP.NET Core 10 MVC (controllers + Razor views) |
| ORM | Entity Framework Core 10 (`Microsoft.EntityFrameworkCore` 10.0.x) |
| Database | PostgreSQL via `Npgsql.EntityFrameworkCore.PostgreSQL` |
| Auth | ASP.NET Core Identity (`AddDefaultIdentity<IdentityUser>`) with the scaffolded Identity UI under `Areas/Identity` |
| Object storage | `Genbox.SimpleS3.AmazonS3` (S3-compatible), for app icons/screenshots/binaries |
| Frontend | Razor + Bootstrap 5 + jQuery, vendored under `wwwroot/lib` |

All Microsoft/Npgsql package references are on the 10.0.x line to match the
target framework; keep them aligned when bumping versions.

## Layout

```
Program.cs                 Composition root: DI registrations + HTTP pipeline
Controllers/               MVC + API controllers
Services/                  Business logic; each file declares its own I*Service interface
Repositories/              Data access; each file declares its own I*Repository interface
Models/                    EF entities (Application, Release, Variant, Comment, AppCategories)
Models/DAO/                Read/response records returned out of services to views & API
Models/Inputs/             Request/input records bound from HTTP
Models/Enums/              TargetPlatform, CpuArchitecture, and platform-specific enums
Models/Exceptions/         NotFoundException
Models/StorefrontDbContext.cs
Views/                     Razor views (Home, Application, Submit, Shared)
Areas/Identity/Pages/      Scaffolded Identity UI — do not hand-edit unless asked
wwwroot/                   Static assets; wwwroot/lib is vendored third-party, never edit
Storefront.AppHost/        Aspire AppHost for local dev (Postgres, RustFS S3, the app, the Angular portal)
Storefront.ServiceDefaults/ Aspire service defaults (OpenTelemetry, health checks), used by Program.cs
tests/                     xUnit tests
```

`Storefront.csproj` sits at the repo root, so it excludes `tests/**`,
`Storefront.AppHost/**` and `Storefront.ServiceDefaults/**` via `DefaultItemExcludes`;
add any new subfolder project there too.

## Architecture and conventions

### Layering — Controller → Service → Repository → DbContext

This is the rule the recent history has been converging on, and new code must
follow it:

- **Repositories** own all `StorefrontDbContext` access. They return **entities**
  (`Application`, `Release`, `Variant`) — as `IQueryable<T>` for query methods
  that callers may still compose over, or as materialized entities for
  single-item and write methods.
- **Services** own business rules and are the only layer that converts entities
  to DAOs. They never touch `DbContext` directly.
- **Controllers** are thin: validate inputs, call one service, map exceptions to
  status codes/views, log failures.

### Interfaces live beside their implementation

Each service/repository file declares its interface and its class in the same
file, in the same namespace (`Storefront.Services` / `Storefront.Repositories`).
There is no separate `Interfaces/` folder — keep it that way.

Every service and repository is registered as scoped in `Program.cs`; register
any new one there too. Controllers inject `ILogger<T>`, never plain `ILogger`
(the container cannot resolve the non-generic one).

### Primary constructors for DI

Every service, repository, controller, and the `DbContext` uses C# primary
constructor injection:

```csharp
public class ReleaseService(IReleaseRepository releaseRepository) : IReleaseService
```

Match this style; do not introduce explicit constructors with field assignment.

### DAO records and `MapFromEntity`

Entity → DAO mapping is expressed as a **static `Expression<Func<TEntity, TDao>>`
named `MapFromEntity`**, plus a compiled `Func<>` named `FromEntity`:

```csharp
public static readonly Expression<Func<Variant, VariantDao>> MapFromEntity = variant => new VariantDao { ... };
public static readonly Func<Variant, VariantDao> FromEntity = MapFromEntity.Compile();
```

- Use `MapFromEntity` inside `.Select(...)` over an `IQueryable` so the projection
  translates to SQL.
- Use `FromEntity` on an already-materialized entity.
- There is no AutoMapper; add mappings by hand in this shape.

DAOs are `record` types with `required`/`init` members. Inputs
(`ApplicationInput`, `ReleaseInput`, `VariantInput`) live in `Models/Inputs` —
never bind an EF entity directly from a request body.

### Error handling

- Services throw `NotFoundException` (`Models/Exceptions`) when an entity is
  missing; repositories throw `ArgumentException` for a missing parent.
- Controllers catch `NotFoundException` → `NotFound()`, `ArgumentException` →
  `BadRequest(ex.Message)`, and a final `catch (Exception ex)` that logs via
  `logger.LogError(ex, "...")` and returns
  `StatusCode(500, "An error occurred while processing your request.")`.
  Reuse that exact shape for new endpoints.

### Routing — two kinds of controllers coexist

- **API controllers**: `[ApiController]` + explicit `[Route("api/...")]`,
  deriving from `ControllerBase`, returning `Ok(...)`/`Created...`.
  Examples: `DevelopersController` (`api/developers/applications`, the
  developer portal's create/list/get/icon endpoints, owner-scoped),
  `DeveloperReleasesController`
  (`api/developers/applications/{applicationId:guid}/releases`, the portal's
  release CRUD and binary upload, owner-scoped),
  `ReleasesController` (`api/applications/{applicationId:guid}/releases`) and
  `VariantsController` (`api/releases/{releaseId:guid}/variants`), which are
  public and read-only,
  `AppCategoriesController`.
- **View controllers**: `HomeController`, `ApplicationController`,
  `SubmitController`, `SearchController`, deriving from `Controller` and returning `View(...)`,
  served by the conventional route `{controller=Home}/{action=Index}/{id?}`.
  Exception: `ApplicationController.Details` is attribute-routed to the site
  root as `/{applicationId:guid}`. View controllers map errors to
  `View("Error", new ErrorViewModel { ... })` instead of `StatusCode(500, ...)`.
- The scaffolded Identity UI is served through `MapRazorPages()`.
- The Angular developer portal (`storefront-developer-portal` repo) is served
  from the same host and authenticates with the Identity cookie: no CORS, no
  tokens. Signed-out `[ApiController]` requests get 401/403 instead of a login
  redirect (ASP.NET Core 10 default; `ApiAuthenticationTests` guards it).
  Uploads go through the API, which streams them to S3. A binary upload is the
  raw request body (`POST .../releases/{releaseId}/variants?fileName=...&cpuArchitectures=...`),
  capped at `ReleaseService.MaxBinaryBytes` (2 GB) by `[RequestSizeLimit]`, and
  sent to S3 as a multipart upload 16 MB at a time
  (`ApplicationObjectStorageRepository.UploadBinaryAsync`). Don't use
  SimpleS3's own `UploadMultipartAsync` on a request body: it reads
  synchronously, which Kestrel forbids.

Write-endpoints are gated with `[Authorize(Roles = "Administrator,Developer")]`;
the caller's id comes from `User.FindFirstValue(ClaimTypes.NameIdentifier)`.
Roles are enabled (`AddRoles<IdentityRole>()`).

### Domain model

- `Application` 1—* `Release` 1—* `Variant`; `Application` also has `Comments`
  and a seeded `AppCategories` category.
- User references are Identity `string` ids with an `IdentityUser` navigation:
  `Application.OwnerId`/`Owner` and `Comment.UserId`/`User`.
- `Application.DownloadCount` drives the "most popular" ordering.
- `TargetPlatform` (Windows/Android/MacOs/Linux) lives on `Release`;
  `Variant.CpuArchitectures` (a `cpu_architecture[]` column, default
  `[Universal]`) lists every CPU a binary runs on, so fat binaries such as Mac
  Universal 2 (`[X64, Arm64]`) or PowerPC/Intel (`[PowerPC, X86]`) are one
  variant. `Universal` means architecture-independent and can't be combined.
  `ReleaseService` enforces which CPUs each platform accepts (PowerPC and M68k
  are Mac-only). The optional `AndroidScreenDensity`, `Language`,
  `MinOsVersion` also live on `Variant`.
- `TargetPlatform`, `CpuArchitecture`, and `AndroidScreenDensity` are mapped as
  **native PostgreSQL enums**: `builder.HasPostgresEnum<T>()` in
  `StorefrontDbContext.OnModelCreating` creates the types, and
  `npgsql.MapEnum<T>()` in the `UseNpgsql` call in `Program.cs` makes the
  columns use them (without it they silently become `integer`). A new
  native enum needs both. Adding or reordering members of those
  enums is a schema change and needs a migration.
- The 22 `AppCategories` rows are seeded with `HasData` — changing that list is
  also a migration.
- `Models/Enums/WindowsEnums.cs` and `MacOsEnums.cs` (`WindowsVersion`,
  `WindowsCpuPlatform`, `MacOSPlatforms`, `AndroidCpuPlatform`) are legacy from
  an earlier per-platform design and are largely unused by the current
  `Release`/`Variant` model — only `WindowsApplicationVariantDao` still
  references one. Prefer the shared `CpuArchitecture`/`TargetPlatform` enums for
  new work.
- Binaries are not stored in the database: `Variant.ObjectKeyInStorage` holds the
  S3 object key, `{applicationId}/releases/{releaseId}/{variantId}/{fileName}`
  in the `application` bucket, uploaded without a public ACL. `ReleaseService`
  checks each platform's allowed extensions and the file's leading bytes, and
  records `FileSizeBytes` and `Sha256` while streaming
  (`Services/BinaryUploadStream.cs`). Deleting a variant or release deletes its
  objects. The store downloads a binary through
  `GET /api/releases/{releaseId}/variants/{variantId}/download`, which increments
  `Application.DownloadCount` and redirects to a 5-minute presigned S3 URL that
  sets the file name and content type as response overrides (the objects carry
  neither). The Details page links the newest release with binaries per platform.
  Icons go to `{applicationId}/listing/icons/store_icon_512.png` in the
  same bucket, public-read.
- Store search (`GET /Search?q=&category=&platform=&sort=&page=`) is all query
  string, so every result list is a link. `Application.SearchVector` is a stored
  generated `tsvector` (English config, name > pitch > description) with a GIN
  index; never set it. A platform counts as supported only when a release on it
  has at least one uploaded variant, for both the filter and
  `SupportedPlatforms`. `ApplicationService.NormalizeSearch` drops values the
  store can't search by instead of returning an error.
- Releases are unique per (`ApplicationId`, `Platform`, `VersionId`). Linux
  releases are rejected for now.

## Development workflow

The .NET SDK is **not preinstalled** in the remote container, and
`dot.net`/`builds.dotnet.microsoft.com` are blocked by the proxy, but Ubuntu's
own package works: `apt-get update && apt-get install -y dotnet-sdk-10.0`, then
`dotnet tool install --global dotnet-ef --version 10.0.12` (add
`~/.dotnet/tools` to `PATH`). `apt-get install -y postgresql` gives a local
database to apply migrations against. Do not claim a change compiles unless you
actually built it.

When an SDK is available, the standard commands are:

```bash
dotnet restore
dotnet build
dotnet run                                  # https://localhost:xxxx
dotnet ef migrations add <Name>             # requires a design-time DbContext + connection string
dotnet ef database update
```

### Tests and CI

`tests/Storefront.Tests` is an xUnit project that boots the real `Program.cs`
through `WebApplicationFactory<Program>` (`StorefrontFactory`) with placeholder
connection-string and S3 settings, so it needs no database or S3. It enables
`ValidateOnBuild`/`ValidateScopes` and checks that every controller can be
constructed from the container: a missing service registration or a non-generic
`ILogger` fails it. Run with `dotnet test`. The web project excludes `tests/**`
via `DefaultItemExcludes`, so keep test code there.

`.github/workflows/ci.yml` restores, builds, and tests `Storefront.sln` on .NET
10 for pushes to `main` and for every pull request.

### Local dev with Aspire

`dotnet run --project Storefront.AppHost` starts PostgreSQL (`postgres` + pgweb),
RustFS as the S3-compatible store (`s3`, fixed host port 9000, console 9001), a
one-off AWS CLI container (`s3-setup`) that creates the `application` bucket and
a bucket policy making `*/listing/*` publicly readable, the app on
http://localhost:5000 (no launchSettings; the AppHost sets the port and
`ASPNETCORE_ENVIRONMENT=Development`), and the developer portal with `ng serve`
on 4200 from a sibling checkout (`../storefront-developer-portal`, override
with `Portal:Path`). It injects `ConnectionStrings:DefaultConnection`,
`S3:*` including `S3:ServiceUrl`, and `Database:MigrateOnStartup=true`.

- MinIO is not used: its Docker Hub images are gone, and like RustFS it rejects
  our SSE-S3 (`AES256`) uploads unless a KMS/master key is configured. The
  AppHost derives `RUSTFS_SSE_S3_MASTER_KEY` from the generated S3 secret.
- RustFS ignores per-object ACLs, hence the bucket policy for public icons.
- The AppHost uses NuGet-delivered DCP/dashboard (`AspireUseCliBundle` off,
  `ASPIRE010` suppressed) so plain `dotnet run` and IDE F5 work without the
  Aspire CLI.

### Configuration

- `appsettings.Development.json` holds a local-only placeholder
  `ConnectionStrings:DefaultConnection`
  (`Host=localhost;Database=storefront;Username=storefront;Password=storefront`)
  and an empty `S3` section. `appsettings.json` has neither; other environments
  supply them via user secrets or environment
  (`ConnectionStrings__DefaultConnection=Host=...;Database=...;Username=...;Password=...`).
- `AmazonS3Client` is built from the `S3` section (`S3:KeyId`, `S3:SecretKey`,
  `S3:Region`, where `Region` is an `AmazonS3Region` enum name such as
  `UsEast1`). It is resolved lazily, so the app starts without it, but icon
  upload fails until it is supplied via user secrets or environment
  (`S3__KeyId=...`). `S3:PublicUrl` is the public base URL of the `application`
  bucket (e.g. `https://application.s3.us-east-1.amazonaws.com`); an icon upload
  sets `Application.StoreIconUrl` from it and fails without it. `S3:ServiceUrl`
  (optional) points the client at an S3-compatible store instead of AWS, with
  path-style addressing.
- `Database:MigrateOnStartup` (default off; the AppHost sets it) applies EF
  migrations when the app starts.
- Never commit connection strings, S3 keys, or other secrets.

### Migrations

`Migrations/` starts with `InitialCreate`. Generate later ones with
`dotnet ef migrations add <Name>`; do not hand-write migration files.

## Known gaps (do not mistake these for working code)

Useful context before changing something that looks broken — it probably is.
Fix them when they are in scope for your task; mention them otherwise.

1. **Comments are never displayed or created.** `ICommentService` is
   registered but no controller uses it; `ApplicationDao.Comments` is never
   populated, so the Details page's comment section is always empty. There is no
   endpoint for posting comments, and `Comment` has no timestamp for ordering.
2. **No role assignment.** Roles are enabled, but nothing seeds the
   `Administrator`/`Developer` roles or assigns them, so role-gated endpoints
   (including `/Submit`) are unreachable until rows are added to
   `AspNetRoles`/`AspNetUserRoles` by hand.
3. **Release/variant submission pages are mockups.** `SubmitController` serves
   `Views/Submit/{Android,Mac,Windows}Release` and `MacVariants`, but their forms
   post nowhere. Only `Submit/Index` (create application) is wired up. Release
   management and binary upload exist as an API (`DeveloperReleasesController`)
   for the Angular portal, which doesn't call it yet.
4. `AppCategoriesController` has no namespace declaration and derives from
   `Controller` rather than `ControllerBase`.

## Working agreements

- Keep changes minimal and in the established layering; do not introduce new
  architectural patterns (mediator, AutoMapper, separate interface assemblies)
  without being asked.
- Never edit `wwwroot/lib/**` (vendored Bootstrap/jQuery) or regenerate
  `Areas/Identity` scaffolding as a side effect.
- Commit messages in this repo are short imperative summaries
  ("Add current services and repositories for DI", "Code cleanup for ApplicationService").
  Match that.
- Development happens on feature branches; `main` is the default branch.
