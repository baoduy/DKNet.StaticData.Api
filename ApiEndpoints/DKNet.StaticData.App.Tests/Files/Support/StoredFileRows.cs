using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using DKNet.StaticData.Infra.Contexts;

namespace DKNet.StaticData.App.Tests.Files.Support;

/// <summary>
/// Moves a stored file's or a file group's activity dates, for scenarios set months or on given days in the past, and
/// rewrites a stored file's name and storage key, for files stored before a later upload rule. The
/// table and column names are read from the service's own EF Core model of the entity, so the test names no schema
/// detail.
/// </summary>
internal static class StoredFileRows
{
    /// <summary>Sets the file's creation time to <paramref name="createdOn"/> and clears its update time.</summary>
    public static Task SetCreatedOnAsync(FilesApi api, Guid fileId, DateTimeOffset createdOn) =>
        SetActivityAsync(api, "StoredFile", fileId, createdOn, updatedOn: null);

    /// <summary>
    /// Sets the creation time of the <paramref name="entity"/> record <paramref name="id"/> (an EF Core entity name such as
    /// <c>StoredFile</c> or <c>FileGroup</c>) to <paramref name="createdOn"/> and its update time to
    /// <paramref name="updatedOn"/>, or clears it.
    /// </summary>
    public static async Task SetActivityAsync(
        FilesApi api,
        string entity,
        Guid id,
        DateTimeOffset createdOn,
        DateTimeOffset? updatedOn)
    {
        var (name, column) = Table(api, entity);
        var changed = await api.Server.ExecuteAsync(
            api.Host.ConnectionString,
            $"UPDATE {name} SET {column("CreatedOn")} = @createdOn, {column("UpdatedOn")} = " +
            (updatedOn is null ? "NULL" : "@updatedOn") + $" WHERE {column("Id")} = @id",
            [("createdOn", createdOn), ("id", id), .. updatedOn is { } u ? new[] { ("updatedOn", (object)u) } : []]);
        changed.ShouldBe(1);
    }

    /// <summary>
    /// Rewrites the file's name, content type and storage key to <paramref name="fileName"/>,
    /// <paramref name="contentType"/> and <paramref name="storageKey"/>, leaving every other detail as it is.
    /// </summary>
    public static async Task SetStoredAsAsync(FilesApi api, Guid fileId, string fileName, string contentType, string storageKey)
    {
        var (name, column) = Table(api, "StoredFile");
        var changed = await api.Server.ExecuteAsync(
            api.Host.ConnectionString,
            $"UPDATE {name} SET {column("FileName")} = @fileName, {column("ContentType")} = @contentType, " +
            $"{column("StorageKey")} = @storageKey WHERE {column("Id")} = @id",
            ("fileName", fileName), ("contentType", contentType), ("storageKey", storageKey), ("id", fileId));
        changed.ShouldBe(1);
    }

    /// <summary>The quoted table name of <paramref name="entity"/>, and its quoted column name per property name.</summary>
    private static (string Name, Func<string, string> Column) Table(FilesApi api, string entity)
    {
        using var scope = api.Host.Services.CreateScope();
        var model = scope.ServiceProvider.GetRequiredService<CoreDbContext>().Model;
        var type = model.GetEntityTypes().SingleOrDefault(e => e.ClrType.Name == entity)
                   ?? throw new ShouldAssertException($"the service's model has no {entity} entity");
        var table = StoreObjectIdentifier.Table(type.GetTableName()!, type.GetSchema());
        var s = api.Server;
        var name = table.Schema is null ? s.Quote(table.Name) : $"{s.Quote(table.Schema)}.{s.Quote(table.Name)}";
        return (name, property => s.Quote(type.FindProperty(property)!.GetColumnName(table)!));
    }
}
