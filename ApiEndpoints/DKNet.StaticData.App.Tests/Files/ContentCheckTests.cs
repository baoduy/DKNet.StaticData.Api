using System.Buffers.Binary;
using System.IO.Compression;
using DKNet.StaticData.App.Tests.FileGroups.Support;
using DKNet.StaticData.App.Tests.Files.Support;
using DKNet.StaticData.App.TestSupport;

namespace DKNet.StaticData.App.Tests.Files;

/// <summary>
/// Spec DRK-2686 §5 "The upload checks a file's content as well as its extension": the first bytes of every upload are
/// checked against its extension's content rule, a <c>.docx</c> or <c>.xlsx</c> must list its Office parts, and only the
/// 9 types with a content rule can be allowed. The host-start scenarios are in
/// <see cref="Unit.Files.StorageSettingsTests"/>.
/// </summary>
public sealed class ContentCheckTests(FilesHost hosts) : IClassFixture<FilesHost>
{
    private const string NotAllowed = "The file type is not allowed.";

    public static IEnumerable<object[]> MatchingFiles => Databases.With(
        ["invoice.pdf", "bytes starting with \"%PDF-1.7\""],
        ["INVOICE.PDF", "bytes starting with \"%PDF-1.7\""],
        ["logo.png", "bytes starting with the PNG header"],
        ["photo.jpg", "bytes starting with the JPEG header"],
        ["photo.jpeg", "bytes starting with the JPEG header"],
        ["banner.gif", "bytes starting with \"GIF87a\""],
        ["animation.gif", "bytes starting with \"GIF89a\""],
        ["letter.doc", "bytes starting with the old Office header"],
        ["budget.xls", "bytes starting with the old Office header"],
        ["contract.docx", "a Word archive holding its Office part list and main Word part"],
        ["forecast.xlsx", "an Excel archive holding its Office part list and main Excel part"]);

    /// <summary>Scenario Outline: A file whose bytes match its extension is stored.</summary>
    [Theory]
    [MemberData(nameof(MatchingFiles))]
    public async Task AFileWhoseBytesMatchItsExtensionIsStored(TestDatabase database, string name, string content)
    {
        var api = await hosts.OnAsync(database);

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", name, Content(content), FilesApi.NewKey());

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        (await api.FileNamesAsync("customer-1")).ShouldBe([name]);
    }

    /// <summary>Scenario: The content type still comes from the extension.</summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task TheContentTypeStillComesFromTheExtension(TestDatabase database)
    {
        var api = await hosts.OnAsync(database);

        using var response = await api.UploadAsync(
            Callers.OnboardingSvc, "customer-1", "invoice.pdf", Content("bytes starting with \"%PDF-1.7\""), FilesApi.NewKey(),
            declaredType: "image/png");

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        var fileId = (await response.JsonAsync()).GetProperty("fileId").GetGuid();
        (await api.FileAsync("customer-1", fileId)).GetProperty("contentType").GetString().ShouldBe("application/pdf");
    }

    public static IEnumerable<object[]> MismatchedFiles => Databases.With(
        ["invoice.pdf", "the bytes of a Windows executable"],
        ["INVOICE.PDF", "the bytes of a Windows executable"],
        ["logo.png", "bytes starting with the JPEG header"],
        ["photo.jpg", "bytes starting with the PNG header"],
        ["banner.gif", "bytes starting with \"GIF90a\""],
        ["letter.doc", "bytes starting with the ZIP header"],
        ["budget.xls", "bytes starting with \"%PDF-1.7\""],
        ["contract.docx", "bytes starting with \"%PDF-1.7\""],
        ["forecast.xlsx", "the bytes of a Windows executable"]);

    /// <summary>Scenario Outline: A file whose first bytes do not match its extension is refused.</summary>
    [Theory]
    [MemberData(nameof(MismatchedFiles))]
    public async Task AFileWhoseFirstBytesDoNotMatchItsExtensionIsRefused(TestDatabase database, string name, string content)
    {
        var api = await hosts.OnAsync(database);

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", name, Content(content), FilesApi.NewKey());

        await ShouldBeRefusedAsync(response, NotAllowed);
        ShouldHaveLoggedRefusal(api, "content");
        await ShouldStoreNothingAsync(api);
    }

    /// <summary>Scenario: A file shorter than its rule's first bytes is refused.</summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task AFileShorterThanItsRulesFirstBytesIsRefused(TestDatabase database)
    {
        var api = await hosts.OnAsync(database);

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", "invoice.pdf", "%PDF"u8.ToArray(), FilesApi.NewKey());

        await ShouldBeRefusedAsync(response, NotAllowed);
        ShouldHaveLoggedRefusal(api, "content");
    }

    /// <summary>
    /// Brief DRK-2702 §6a D4, the boundary beside the scenario above: a file exactly as long as its rule's first bytes
    /// (the 5 bytes <c>%PDF-</c>) passes.
    /// </summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task AFileExactlyAsLongAsItsRulesFirstBytesIsStored(TestDatabase database)
    {
        var api = await hosts.OnAsync(database);

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", "invoice.pdf", "%PDF-"u8.ToArray(), FilesApi.NewKey());

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
        (await api.FileNamesAsync("customer-1")).ShouldBe(["invoice.pdf"]);
    }

    public static IEnumerable<object[]> NotOfficeArchives => Databases.With(
        ["report.docx", "a plain ZIP archive holding only \"notes.txt\""],
        ["report.xlsx", "a plain ZIP archive holding only \"notes.txt\""],
        ["contract.docx", "an archive holding its Office part list but no main Word part"],
        ["forecast.xlsx", "an archive holding its Office part list but no main Excel part"],
        ["contract.docx", "an archive holding its main Word part but no Office part list"]);

    /// <summary>Scenario Outline: A Word or Excel file must be a real Office archive.</summary>
    [Theory]
    [MemberData(nameof(NotOfficeArchives))]
    public async Task AWordOrExcelFileMustBeARealOfficeArchive(TestDatabase database, string name, string content)
    {
        var api = await hosts.OnAsync(database);

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", name, Content(content), FilesApi.NewKey());

        await ShouldBeRefusedAsync(response, NotAllowed);
        await ShouldStoreNothingAsync(api);
    }

    /// <summary>
    /// Scenario Outline: A Word or Excel file must be a real Office archive — the row "the ZIP header followed by bytes
    /// that hold no readable list of parts", in a test of its own (spec DRK-2686 gate note 5).
    /// </summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task AnArchiveWithNoReadableListOfPartsIsRefused(TestDatabase database)
    {
        var api = await hosts.OnAsync(database);
        var content = Content("the ZIP header followed by bytes that hold no readable list of parts");

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", "forecast.xlsx", content, FilesApi.NewKey());

        await ShouldBeRefusedAsync(response, NotAllowed);
        await ShouldStoreNothingAsync(api);
    }

    /// <summary>Scenario: Office part names are matched ignoring case.</summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task OfficePartNamesAreMatchedIgnoringCase(TestDatabase database)
    {
        var api = await hosts.OnAsync(database);
        var content = Content("a Word archive whose main Word part is named in capital letters");

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", "contract.docx", content, FilesApi.NewKey());

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    /// <summary>Scenario: The service reads only the part names of an Office archive.</summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task TheServiceReadsOnlyThePartNamesOfAnOfficeArchive(TestDatabase database)
    {
        var api = await hosts.OnAsync(database);
        var content = WithDamagedPackedData(Archive("[Content_Types].xml", "xl/workbook.xml"));
        // the packed data really is damaged: reading a part fails
        Should.Throw<InvalidDataException>(() => ReadEveryPart(content));

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", "forecast.xlsx", content, FilesApi.NewKey());

        await response.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    /// <summary>Scenario: An empty file is refused by the size check, as today.</summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task AnEmptyFileIsRefusedByTheSizeCheckAsToday(TestDatabase database)
    {
        var api = await hosts.OnAsync(database);

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", "invoice.pdf", [], FilesApi.NewKey());

        await ShouldBeRefusedAsync(response, "The file is empty.");
        ShouldHaveLoggedRefusal(api, "size");
    }

    /// <summary>Scenario: The content check runs before the file group check.</summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task TheContentCheckRunsBeforeTheFileGroupCheck(TestDatabase database)
    {
        var api = await hosts.OnAsync(database);
        var groupId = Guid.Parse("5b0c7a52-3f4e-4d8e-9a11-2c6f0e9d1b77");
        using (var group = await api.ReadGroupAsync(Callers.OnboardingSvc, "customer-1", groupId))
        {
            await group.ShouldHaveStatusAsync(HttpStatusCode.NotFound);
        }

        var form = FilesApi.Form(("invoice.pdf", Content("the bytes of a Windows executable"), "application/octet-stream"));
        form.Add(new StringContent(groupId.ToString()), "groupId");
        using var response = await api.SendAsync(
            HttpMethod.Post, FilesApi.Route + FilesApi.OwnerQuery("customer-1"), Callers.OnboardingSvc, form, FilesApi.NewKey());

        await ShouldBeRefusedAsync(response, NotAllowed);
        ShouldHaveLoggedRefusal(api, "content");
    }

    public static IEnumerable<object[]> TypesOutsideThe9 => Databases.With(
        ["notes.txt"],
        ["export.csv"],
        ["payload.json"],
        ["feed.xml"],
        ["archive.zip"],
        ["clip.mp4"]);

    /// <summary>Scenario Outline: A type outside the 9 is refused on default settings.</summary>
    /// <remarks>The class's hosts set no <c>Files:AllowedExtensions</c>, so they run with the default allow-list.</remarks>
    [Theory]
    [MemberData(nameof(TypesOutsideThe9))]
    public async Task ATypeOutsideThe9IsRefusedOnDefaultSettings(TestDatabase database, string name)
    {
        var api = await hosts.OnAsync(database);

        using var response = await api.UploadAsync(Callers.OnboardingSvc, "customer-1", name, Bytes.Of(1024), FilesApi.NewKey());

        await ShouldBeRefusedAsync(response, NotAllowed);
        ShouldHaveLoggedRefusal(api, "extension");
    }

    /// <summary>
    /// Scenario: A host with fewer of the 9 types accepts only those types — and, under the same list, accepts
    /// <c>logo.png</c> with the PNG header (spec DRK-2686 gate note 2).
    /// </summary>
    [Theory]
    [MemberData(nameof(Databases.Both), MemberType = typeof(Databases))]
    public async Task AHostWithFewerOfThe9TypesAcceptsOnlyThoseTypes(TestDatabase database)
    {
        var api = await hosts.OnFreshDatabaseAsync(database, settings: new Dictionary<string, string?>
        {
            ["Files__AllowedExtensions__0"] = ".pdf",
            ["Files__AllowedExtensions__1"] = ".PNG"
        });

        using var jpeg = await api.UploadAsync(
            Callers.OnboardingSvc, "customer-1", "photo.jpg", Content("bytes starting with the JPEG header"), FilesApi.NewKey());
        using var png = await api.UploadAsync(
            Callers.OnboardingSvc, "customer-1", "logo.png", Content("bytes starting with the PNG header"), FilesApi.NewKey());

        await ShouldBeRefusedAsync(jpeg, NotAllowed);
        ShouldHaveLoggedRefusal(api, "extension");
        await png.ShouldHaveStatusAsync(HttpStatusCode.Created);
        (await api.FileNamesAsync("customer-1")).ShouldBe(["logo.png"]);
    }

    public static IEnumerable<object[]> ActionsOnAnOlderFile => Databases.With(
        ["reads the details of", HttpStatusCode.OK],
        ["downloads", HttpStatusCode.OK],
        ["links to file group \"onboarding-pack\"", HttpStatusCode.OK],
        ["deletes", HttpStatusCode.NoContent]);

    /// <summary>Scenario Outline: A file stored before the content check keeps working.</summary>
    [Theory]
    [MemberData(nameof(ActionsOnAnOlderFile))]
    public async Task AFileStoredBeforeTheContentCheckKeepsWorking(TestDatabase database, string action, HttpStatusCode status)
    {
        var api = await hosts.OnAsync(database);
        var fileId = await LegacyFiles.HasTextFileStoredBeforeTheContentCheckAsync(api, "customer-1", "notes-2026-10.txt", 1_200);
        // spec DRK-2686 gate note 3: the link row's group
        var groupId = await api.HasGroupAsync("customer-1", "onboarding-pack");

        using var response = action switch
        {
            "reads the details of" => await api.ReadAsync(Callers.OnboardingSvc, "customer-1", fileId),
            "downloads" => await api.DownloadAsync(Callers.OnboardingSvc, "customer-1", fileId),
            "links to file group \"onboarding-pack\"" => await api.LinkAsync(
                Callers.OnboardingSvc, "customer-1", fileId, FileGroupsApi.LinkBody(groupId), "\"1\""),
            "deletes" => await api.DeleteAsync(Callers.OnboardingSvc, "customer-1", fileId),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        await response.ShouldHaveStatusAsync(status);
    }

    /// <summary>The bytes a scenario's content phrase names; 1,024 bytes for "bytes starting with …".</summary>
    private static byte[] Content(string content) => content switch
    {
        "bytes starting with \"%PDF-1.7\"" => Starting("%PDF-1.7"u8),
        "bytes starting with the PNG header" => Starting([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        "bytes starting with the JPEG header" => Starting([0xFF, 0xD8, 0xFF]),
        "bytes starting with \"GIF87a\"" => Starting("GIF87a"u8),
        "bytes starting with \"GIF89a\"" => Starting("GIF89a"u8),
        "bytes starting with \"GIF90a\"" => Starting("GIF90a"u8),
        "bytes starting with the old Office header" => Starting([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]),
        "bytes starting with the ZIP header" => Starting([0x50, 0x4B, 0x03, 0x04]),
        // the DOS header every Windows executable starts with: "MZ", then the DOS stub's fields
        "the bytes of a Windows executable" => Starting([0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0xFF, 0xFF]),
        "a Word archive holding its Office part list and main Word part" => Archive("[Content_Types].xml", "word/document.xml"),
        "an Excel archive holding its Office part list and main Excel part" => Archive("[Content_Types].xml", "xl/workbook.xml"),
        "a Word archive whose main Word part is named in capital letters" => Archive("[Content_Types].xml", "WORD/DOCUMENT.XML"),
        "a plain ZIP archive holding only \"notes.txt\"" => Archive("notes.txt"),
        "an archive holding its Office part list but no main Word part" => Archive("[Content_Types].xml", "_rels/.rels"),
        "an archive holding its Office part list but no main Excel part" => Archive("[Content_Types].xml", "_rels/.rels"),
        "an archive holding its main Word part but no Office part list" => Archive("_rels/.rels", "word/document.xml"),
        // a ZIP archive's list of parts is its central directory at the end: there is none here
        "the ZIP header followed by bytes that hold no readable list of parts" => Starting([0x50, 0x4B, 0x03, 0x04]),
        _ => throw new ArgumentOutOfRangeException(nameof(content), content, null)
    };

    /// <summary>1,024 bytes: <paramref name="header"/>, then zeros.</summary>
    private static byte[] Starting(ReadOnlySpan<byte> header)
    {
        var bytes = new byte[1024];
        header.CopyTo(bytes);
        return bytes;
    }

    /// <summary>A ZIP archive holding one packed part per name in <paramref name="parts"/>, each a short XML text.</summary>
    private static byte[] Archive(params string[] parts)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var part in parts)
            {
                using var writer = new StreamWriter(archive.CreateEntry(part, CompressionLevel.Optimal).Open());
                writer.Write($"<part name=\"{part}\">{new string('x', 256)}</part>");
            }
        }

        return stream.ToArray();
    }

    /// <summary>
    /// <paramref name="archive"/> with the packed data of every part overwritten by <c>FF</c> bytes; the list of parts
    /// and each part's local header are left as they are. A local header is <c>50 4B 03 04</c>, the packed size at
    /// offset 18, the name length at 26 and the extra field length at 28; the packed data follows its 30 bytes, name
    /// and extra field.
    /// </summary>
    private static byte[] WithDamagedPackedData(byte[] archive)
    {
        var at = 0;
        while (BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(at)) == 0x04034B50)
        {
            var packedSize = BinaryPrimitives.ReadInt32LittleEndian(archive.AsSpan(at + 18));
            var data = at + 30 + BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(at + 26)) +
                       BinaryPrimitives.ReadUInt16LittleEndian(archive.AsSpan(at + 28));
            archive.AsSpan(data, packedSize).Fill(0xFF);
            at = data + packedSize;
        }

        return archive;
    }

    private static void ReadEveryPart(byte[] archive)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        foreach (var part in zip.Entries)
        {
            using var reader = new StreamReader(part.Open());
            _ = reader.ReadToEnd();
        }
    }

    /// <summary>"Then the service answers 400 with &lt;detail&gt;".</summary>
    private static async Task ShouldBeRefusedAsync(HttpResponseMessage response, string detail)
    {
        await response.ShouldBeProblemDetailsAsync(HttpStatusCode.BadRequest);
        (await response.JsonAsync()).GetProperty("detail").GetString().ShouldBe(detail);
    }

    /// <summary>"And the log records "Upload refused" with the reason &lt;reason&gt;" — the caller is "onboarding-svc".</summary>
    private static void ShouldHaveLoggedRefusal(FilesApi api, string reason) =>
        api.Host.LogCapture.Messages.ShouldContain($"Upload refused: {reason}, by onboarding-svc");

    /// <summary>"And no bytes and no file details are stored for owner "customer-1"".</summary>
    private static async Task ShouldStoreNothingAsync(FilesApi api)
    {
        (await api.FileNamesAsync("customer-1")).ShouldBeEmpty();
        api.StoredBlobs().ShouldBeEmpty();
    }
}
