var app = WebApplication.Create(args);
app.MapGet("/", () => "Stands for a CritterWatch console");
app.Run();
