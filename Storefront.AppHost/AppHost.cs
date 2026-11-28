using System.Security.Cryptography;
using System.Text;

// Local development orchestration: `dotnet run --project Storefront.AppHost` starts PostgreSQL and an
// S3-compatible store in containers, the Storefront web app and API, and the Angular developer portal
// with `ng serve`, and opens the Aspire dashboard with every resource's logs and traces.
var builder = DistributedApplication.CreateBuilder(args);

// PostgreSQL. The password is generated on first run and kept in this project's user secrets, and the
// data volume keeps the database between runs.
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume()
    .WithPgWeb();
var database = postgres.AddDatabase("storefront-db", databaseName: "storefront");

// S3-compatible object storage: RustFS, which speaks the S3 API including multipart uploads, SSE-S3 and
// presigned URLs. The secret key is generated once and kept in user secrets like the Postgres password.
const string bucket = "application";
var s3AccessKey = builder.AddParameter("s3-access-key", "storefront");
var s3SecretKey = builder.AddParameter("s3-secret-key",
    new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);

var s3 = builder.AddContainer("s3", "rustfs/rustfs", "1.0.7")
    // Fixed host port: icon URLs are stored in the database with it, so it must not change between runs.
    .WithHttpEndpoint(port: 9000, targetPort: 9000, name: "api")
    .WithHttpEndpoint(port: 9001, targetPort: 9001, name: "console")
    .WithEnvironment("RUSTFS_ACCESS_KEY", s3AccessKey)
    .WithEnvironment("RUSTFS_SECRET_KEY", s3SecretKey)
    .WithEnvironment("RUSTFS_CONSOLE_ENABLE", "true")
    // Uploads ask for SSE-S3 (AES256), which RustFS serves only with a master key. Derive a stable one
    // from the generated secret so objects written in earlier runs stay readable.
    .WithEnvironment(async context =>
    {
        var secret = await s3SecretKey.Resource.GetValueAsync(context.CancellationToken);
        context.EnvironmentVariables["RUSTFS_SSE_S3_MASTER_KEY"] =
            Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes($"storefront-sse:{secret}")));
    })
    .WithVolume("storefront-s3-data", "/data")
    .WithHttpHealthCheck("/health", endpointName: "api");

// Creates the bucket and makes listing assets (icons, screenshots) publicly readable, as the public-read
// ACL does on AWS. Binaries stay private and are downloaded through presigned URLs.
const string publicListingPolicy =
    $$"""{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Principal":{"AWS":["*"]},"Action":["s3:GetObject"],"Resource":["arn:aws:s3:::{{bucket}}/*/listing/*"]}]}""";
var s3Setup = builder.AddContainer("s3-setup", "amazon/aws-cli", "2.27.50")
    .WithEntrypoint("/bin/sh")
    .WithArgs("-c",
        $"aws --endpoint-url \"$S3_ENDPOINT\" s3api head-bucket --bucket {bucket} 2>/dev/null " +
        $"|| aws --endpoint-url \"$S3_ENDPOINT\" s3api create-bucket --bucket {bucket} " +
        $"&& aws --endpoint-url \"$S3_ENDPOINT\" s3api put-bucket-policy --bucket {bucket} --policy '{publicListingPolicy}' " +
        $"&& echo 'Bucket {bucket} is ready.'")
    .WithEnvironment("S3_ENDPOINT", s3.GetEndpoint("api"))
    .WithEnvironment("AWS_ACCESS_KEY_ID", s3AccessKey)
    .WithEnvironment("AWS_SECRET_ACCESS_KEY", s3SecretKey)
    .WithEnvironment("AWS_DEFAULT_REGION", "us-east-1")
    .WaitFor(s3);

var s3Endpoint = s3.GetEndpoint("api");

// The Storefront web app and API. It keeps http://localhost:5000, the port the developer portal's
// proxy.conf.json points at, so the portal reaches it the same way with or without Aspire.
var storefront = builder.AddProject<Projects.Storefront>("storefront", launchProfileName: null)
    .WithHttpEndpoint(port: 5000, name: "http")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithExternalHttpEndpoints()
    .WithReference(database, "DefaultConnection")
    .WithEnvironment("Database__MigrateOnStartup", "true")
    .WithEnvironment("S3__KeyId", s3AccessKey)
    .WithEnvironment("S3__SecretKey", s3SecretKey)
    .WithEnvironment("S3__Region", "UsEast1")
    .WithEnvironment("S3__ServiceUrl", s3Endpoint)
    .WithEnvironment("S3__PublicUrl", ReferenceExpression.Create($"{s3Endpoint}/{bucket}"))
    .WithHttpHealthCheck("/health")
    .WaitFor(database)
    .WaitForCompletion(s3Setup);

// The Angular developer portal, from a checkout of storefront-developer-portal next to this repository
// (override with Portal:Path). `ng serve` keeps hot reload and proxies /api and /Identity to the backend,
// so the portal and the API share an origin as they do in production.
var portalPath = Path.GetFullPath(builder.Configuration["Portal:Path"] ?? "../../storefront-developer-portal",
    builder.AppHostDirectory);
if (File.Exists(Path.Combine(portalPath, "package.json")))
{
    builder.AddJavaScriptApp("portal", portalPath, "start")
        .WithNpm()
        .WithHttpEndpoint(port: 4200, isProxied: false)
        .WithExternalHttpEndpoints()
        .WaitFor(storefront);
}
else
{
    Console.WriteLine($"Developer portal not found at {portalPath}; starting without it. Set Portal:Path to its checkout.");
}

builder.Build().Run();
