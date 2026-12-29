using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Backend.Database;

public static class DatabaseSetup
{
    // EnsureCreated does nothing when the database already has tables, so new tables are added here.
    // New columns in an existing table are not handled.
    public static void CreateMissingTables(AppDbContext db)
    {
        if (db.Database.EnsureCreated()) return;

        var existing = TableNames(db);
        var model = db.GetService<IDesignTimeModel>().Model;
        var missing = db.GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, model.GetRelationalModel())
            .Where(o => o switch
            {
                CreateTableOperation table => !existing.Contains(table.Name),
                CreateIndexOperation index => !existing.Contains(index.Table),
                _ => false
            })
            .ToList();
        if (missing.Count == 0) return;

        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(missing, model);
        db.Database.CreateExecutionStrategy().Execute(() =>
        {
            using var transaction = db.Database.BeginTransaction();
            foreach (var command in commands)
                db.Database.ExecuteSqlRaw(command.CommandText.Replace("{", "{{").Replace("}", "}}"));
            transaction.Commit();
        });
    }

    private static HashSet<string> TableNames(AppDbContext db)
    {
        var sql = db.Database.IsSqlite()
            ? "SELECT name AS \"Value\" FROM sqlite_master WHERE type = 'table'"
            : "SELECT TABLE_NAME AS \"Value\" FROM INFORMATION_SCHEMA.TABLES";
        return db.Database.SqlQueryRaw<string>(sql).ToHashSet();
    }
}
