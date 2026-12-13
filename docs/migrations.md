# Migrations

Each module has its own migrations, in `Infrastructure/Migrations` of its internal project:

```bash
dotnet tool restore
dotnet ef migrations add <Name> \
  --project src/Modules/Sample/Hestia.Modules.Sample \
  --startup-project src/Hestia.Api \
  --context SampleDbContext \
  --output-dir Infrastructure/Migrations
```
