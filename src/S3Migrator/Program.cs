using Amazon.S3;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using S3Migrator.Data;
using S3Migrator.Services;
using Serilog;
using System.Text.Json;


var builder = WebApplication.CreateBuilder(args);
// Serilog
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/migrator-.log", rollingInterval: RollingInterval.Day)
    .CreateLogger();
builder.Logging.ClearProviders();
builder.Logging.AddSerilog(Log.Logger);

// Options
builder.Services.Configure<MigrationOptions>(builder.Configuration.GetSection("Migration"));
builder.Services.Configure<S3Options>(builder.Configuration.GetSection("S3"));
builder.Services.AddSingleton<Metrics>();

// EF Core
builder.Services.AddDbContextFactory<MigrationDbContext>(options =>
{
    var cs = builder.Configuration.GetConnectionString("Default");
    options.UseSqlServer(cs, sql => sql.EnableRetryOnFailure(5, TimeSpan.FromSeconds(5), null));
});

// AWS S3 client
builder.Services.AddSingleton<IAmazonS3>(sp =>
{
    var s3Opts = sp.GetRequiredService<IOptions<S3Options>>().Value;
    var cfg = new AmazonS3Config
    {
        RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(s3Opts.Region),
        Timeout = TimeSpan.FromMinutes(5),
        ForcePathStyle = s3Opts.ForcePathStyle,
        UseHttp = false
    };
    var credentials = new Amazon.Runtime.BasicAWSCredentials(s3Opts.AWS_Key_Id, s3Opts.AWS_Secret_Key);
    return new AmazonS3Client(credentials, cfg);
});
builder.Services.AddSingleton<S3Uploader>();
builder.Services.AddHostedService<MigrationWorker>();


builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddRazorPages();
builder.Services.AddRouting();
var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGet("/metrics.json", (Metrics m) =>
{
    return Results.Json(m.Snapshot(), new JsonSerializerOptions { WriteIndented = false });
});
// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();
app.UseDefaultFiles();
app.UseStaticFiles();
app.Run();
