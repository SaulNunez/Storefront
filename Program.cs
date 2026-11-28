using Genbox.SimpleS3.AmazonS3;
using Genbox.SimpleS3.Core.Abstracts.Enums;
using Genbox.SimpleS3.Core.Common.Authentication;
using Genbox.SimpleS3.Extensions.AmazonS3;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Storefront.Models;
using Storefront.Models.Enums;
using Storefront.Repositories;
using Storefront.Services;

var builder = WebApplication.CreateBuilder(args);

// OpenTelemetry, health checks and service discovery for the Aspire AppHost (Storefront.AppHost).
// Telemetry is only exported when the AppHost supplies an OTLP endpoint.
builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages();

builder.Services.AddDbContext<StorefrontDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"), npgsql => npgsql
        .MapEnum<TargetPlatform>()
        .MapEnum<CpuArchitecture>()
        .MapEnum<AndroidScreenDensity>()));

builder.Services.AddDefaultIdentity<IdentityUser>(options => options.SignIn.RequireConfirmedAccount = true)
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<StorefrontDbContext>();

// Object storage client, configured from the "S3" section (KeyId, SecretKey, Region, and
// ServiceUrl for an S3-compatible store other than AWS, such as the local one the AppHost runs).
// Wrapped in Lazy<> so the client is only built on first use: services that merely
// depend on object storage (e.g. ApplicationService on the home page) still resolve
// when S3 credentials are not configured.
builder.Services.AddSingleton(_ => new Lazy<AmazonS3Client>(() =>
{
    var s3 = builder.Configuration.GetSection("S3");
    var config = new AmazonS3Config(new StringAccessKey(s3["KeyId"]!, s3["SecretKey"]!), Enum.Parse<AmazonS3Region>(s3["Region"]!));
    if (s3["ServiceUrl"] is { Length: > 0 } serviceUrl)
    {
        config.Endpoint = serviceUrl;
        config.NamingMode = NamingMode.PathStyle;
    }
    return new AmazonS3Client(config);
}));

// Register Repositories and Services
builder.Services.AddScoped<IApplicationRepository, ApplicationRepository>();
builder.Services.AddScoped<IReleaseRepository, ReleaseRepository>();
builder.Services.AddScoped<IAppCategoryRepository, AppCategoryRepository>();
builder.Services.AddScoped<ICommentRepository, CommentRepository>();
builder.Services.AddScoped<IApplicationObjectStorageRepository, ApplicationObjectStorageRepository>();
builder.Services.AddScoped<IApplicationService, ApplicationService>();
builder.Services.AddScoped<IReleaseService, ReleaseService>();
builder.Services.AddScoped<IAppCategoryService, AppCategoryService>();
builder.Services.AddScoped<ICommentService, CommentService>();

var app = builder.Build();

// The AppHost sets Database:MigrateOnStartup so a fresh local database gets its schema without a
// separate `dotnet ef database update`. Other environments apply migrations explicitly.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<StorefrontDbContext>();
    db.Database.Migrate();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapControllers();
app.MapRazorPages();
app.MapDefaultEndpoints();

app.Run();
