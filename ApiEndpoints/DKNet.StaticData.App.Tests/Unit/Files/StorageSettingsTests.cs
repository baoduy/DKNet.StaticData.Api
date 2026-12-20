using DKNet.StaticData.Infra.Extensions;
using DKNet.StaticData.Share.Options;
using DKNet.Svc.BlobStorage.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace DKNet.StaticData.App.Tests.Unit.Files;

/// <summary>
/// Spec DRK-2206 §5 "Limits and settings": the operator's blob storage provider and file type allow-list, read when
/// the service starts (<see cref="FileStorageSetup.AddFileStorage"/>), with the setting names of design
/// <c>04-data.md</c> FileSettings. An empty allow-list is the key present with an empty value — what
/// <c>"AllowedExtensions": []</c> in a settings file gives.
/// </summary>
public class StorageSettingsTests
{
    private static readonly string LocalRoot = Path.Combine(Path.GetTempPath(), "staticdata-settings-tests");

    public static TheoryData<string?, string> Providers => new()
    {
        { "", "DKNet.Svc.BlobStorage.Local.LocalBlobService" },
        { "Local", "DKNet.Svc.BlobStorage.Local.LocalBlobService" },
        { "AzureStorage", "DKNet.Svc.BlobStorage.AzureStorage.AzureStorageBlobService" },
        { "AwsS3", "DKNet.Svc.BlobStorage.AwsS3.S3BlobService" },
        // brief DRK-2209 §6a D7: the setting left out, and the name in another case
        { null, "DKNet.Svc.BlobStorage.Local.LocalBlobService" },
        { "local", "DKNet.Svc.BlobStorage.Local.LocalBlobService" }
    };

    /// <summary>Scenario Outline: The operator's setting picks the blob storage provider.</summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public void TheOperatorsSettingPicksTheBlobStorageProvider(string? setting, string provider)
    {
        using var service = Start(new Dictionary<string, string?> { ["BlobStorage:Provider"] = setting });

        service.GetRequiredService<IBlobService>().GetType().FullName.ShouldBe(provider);
    }

    public static TheoryData<string> WrongSettings => new()
    {
        "the blob storage provider to \"Dropbox\"",
        "an empty file type allow-list"
    };

    /// <summary>Scenario Outline: A wrong storage setting stops the service at start.</summary>
    [Theory]
    [MemberData(nameof(WrongSettings))]
    public void AWrongStorageSettingStopsTheServiceAtStart(string setting)
    {
        var settings = setting == "an empty file type allow-list"
            ? new Dictionary<string, string?> { ["Files:AllowedExtensions"] = "" }
            : new Dictionary<string, string?> { ["BlobStorage:Provider"] = "Dropbox" };

        var stopped = Should.Throw<Exception>(() =>
        {
            using var service = Start(settings);
            _ = service.GetRequiredService<IOptions<FileSettings>>().Value;
            _ = service.GetRequiredService<IBlobService>();
        });

        stopped.ShouldNotBeOfType<NotImplementedException>("the service must refuse the setting, not lack the code");
    }

    /// <summary>
    /// Scenario: The default allow-list holds the 9 types with a content rule (spec DRK-2686 §3; it held the design's
    /// 14 extensions before).
    /// </summary>
    [Fact]
    public void TheDefaultAllowListHoldsThe9TypesWithAContentRule()
    {
        using var service = Start([]);

        service.GetRequiredService<IOptions<FileSettings>>().Value.AllowedExtensions.ShouldBe(
            [".pdf", ".png", ".jpg", ".jpeg", ".gif", ".doc", ".docx", ".xls", ".xlsx"],
            ignoreOrder: true);
    }

    public static TheoryData<string> TypesWithoutAContentRule => new() { ".mp4", ".MP4", ".zip", ".txt", ".svg" };

    /// <summary>
    /// Spec DRK-2686 §5, Scenario Outline: The host refuses to start when the allow-list names a type without a content
    /// rule. The start error may name the extension in either case (gate note 4).
    /// </summary>
    [Theory]
    [MemberData(nameof(TypesWithoutAContentRule))]
    public void TheHostRefusesToStartWhenTheAllowListNamesATypeWithoutAContentRule(string extension)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Files:AllowedExtensions:0"] = ".pdf",
            ["Files:AllowedExtensions:1"] = extension
        };

        var stopped = Should.Throw<Exception>(() =>
        {
            using var service = Start(settings);
            _ = service.GetRequiredService<IOptions<FileSettings>>().Value;
        });

        stopped.ShouldNotBeOfType<NotImplementedException>("the service must refuse the setting, not lack the code");
        stopped.Message.ShouldContain(extension, Case.Insensitive);
    }

    /// <summary>Spec DRK-2686 §5, Scenario: An empty allow-list still stops the host.</summary>
    [Fact]
    public void AnEmptyAllowListStillStopsTheHost()
    {
        var stopped = Should.Throw<Exception>(() =>
        {
            using var service = Start(new Dictionary<string, string?> { ["Files:AllowedExtensions"] = "" });
            _ = service.GetRequiredService<IOptions<FileSettings>>().Value;
        });

        stopped.ShouldNotBeOfType<NotImplementedException>("the service must refuse the setting, not lack the code");
    }

    /// <summary>
    /// The services <see cref="FileStorageSetup.AddFileStorage"/> registers from <paramref name="settings"/>, on top of
    /// the settings each provider needs to be built (none of them connects until it is first used).
    /// </summary>
    private static ServiceProvider Start(Dictionary<string, string?> settings)
    {
        var all = new Dictionary<string, string?>
        {
            ["BlobStorage:LocalFolder:RootFolder"] = LocalRoot,
            ["BlobService:AzureStorage:ConnectionString"] = "UseDevelopmentStorage=true",
            ["BlobService:AzureStorage:ContainerName"] = "files",
            ["BlobService:S3:ConnectionString"] = "http://localhost:9000",
            ["BlobService:S3:BucketName"] = "files",
            ["BlobService:S3:AccessKey"] = "test-access-key",
            ["BlobService:S3:Secret"] = "test-secret",
            ["BlobService:S3:RegionEndpointName"] = "us-east-1",
            ["BlobService:S3:ForcePathStyle"] = "true"
        };
        foreach (var (key, value) in settings)
        {
            all[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(all).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddFileStorage(configuration);
        return services.BuildServiceProvider();
    }
}
