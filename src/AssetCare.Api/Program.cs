using AssetCare.Api;

// The demo, kept in memory. AssetCare.Host runs the same app on PostgreSQL.
await (await CareApp.Build(args)).RunAsync();
