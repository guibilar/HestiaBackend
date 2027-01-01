# Migrations

Each module has its own migrations, in `Infrastructure/Migrations` of its internal project:

```bash
dotnet tool restore
dotnet ef migrations add <Name> \
  --project src/Modules/Tasks/Hestia.Modules.Tasks \
  --startup-project src/Hestia.Api \
  --context TasksDbContext \
  --output-dir Infrastructure/Migrations
```
