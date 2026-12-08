var builder = DistributedApplication.CreateBuilder(args);

// SQLite file in the user's local app data, so it survives rebuilds and is not inside the repo.
var dbPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FamiljeKoll", "familjekoll.db");

var api = builder.AddProject<Projects.FamiljeKoll_Api>("api")
    .WithEnvironment("ConnectionStrings__DefaultConnection", $"Data Source={dbPath}")
    .WithEnvironment("Authentication__DisableAuth", "true") // local development only
    .WithExternalHttpEndpoints();

builder.AddViteApp("ui", "../../frontend/familjekoll-ui")
    .WithReference(api);

builder.Build().Run();
