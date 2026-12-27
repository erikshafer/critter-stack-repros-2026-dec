var builder = DistributedApplication.CreateBuilder(args);
#if GENERIC
builder.AddCritterWatch<Projects.Web>("critterwatch");
#elif PATH
builder.AddCritterWatch("critterwatch", "../Web/Web.csproj");
#else
builder.AddDotnetProject("critterwatch", "../Web/Web.csproj").WithHttpEndpoint().AsCritterWatch();
#endif
builder.Build().Run();
