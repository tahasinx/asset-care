using AssetCare.Api;
using AssetCare.Postgres;
using Microsoft.AspNetCore.DataProtection;

// Asset Care on PostgreSQL. ConnectionStrings__Owner creates and updates the tables when the app starts.
// ConnectionStrings__Care is the limited account the app works with. Demo__On=true fills in the invented companies.
var app = await CareApp.Build(args,
    async (config, demo) => await PostgresSessions.Open(Setting(config, "Owner"), Setting(config, "Care"), fresh: demo),
    builder =>
    {
        // Without a lasting key, every restart would sign everybody out.
        if (builder.Configuration["Keys:Folder"] is { Length: > 0 } folder) builder.Services.AddDataProtection().SetApplicationName("AssetCare").PersistKeysToFileSystem(new(folder));
    },
    new() { Args = args, ContentRootPath = AppContext.BaseDirectory, WebRootPath = Path.Combine(AppContext.BaseDirectory, "web") });
await app.RunAsync();

static string Setting(IConfiguration config, string name) => config.GetConnectionString(name) is { Length: > 0 } value ? value : throw new InvalidOperationException($"Set ConnectionStrings__{name} to a PostgreSQL connection string.");
