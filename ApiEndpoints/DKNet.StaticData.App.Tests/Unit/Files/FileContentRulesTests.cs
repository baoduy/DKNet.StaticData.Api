using System.IO.Compression;
using DKNet.StaticData.AppServices.Features.Files;
using DKNet.StaticData.Share.Options;

namespace DKNet.StaticData.App.Tests.Unit.Files;

/// <summary>
/// Brief DRK-2703 §3 rows 6 and 11, §6a D1–D6: the content rule of each of the 9 types, read straight from
/// <see cref="FileContentRules.Passes"/>, and the rule table kept equal to the default allow-list. The scenarios through
/// the upload route are in <see cref="Files.ContentCheckTests"/>.
/// </summary>
public class FileContentRulesTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] OldOffice = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    /// <summary>Row 11: a type with a content rule but not on the default list, or the reverse, is drift.</summary>
    [Fact]
    public void EveryTypeWithAContentRuleIsOnTheDefaultAllowListAndNoOther() =>
        FileContentRules.Extensions.ShouldBe(FileSettings.DefaultAllowedExtensions, ignoreOrder: true);

    public static TheoryData<string, byte[]> Passing => new()
    {
        { ".pdf", "%PDF-1.7"u8.ToArray() },
        // D4: exactly as long as the rule's first bytes
        { ".pdf", "%PDF-"u8.ToArray() },
        // D2: the extension in capitals
        { ".PDF", "%PDF-1.7"u8.ToArray() },
        { ".png", Png },
        { ".jpg", Jpeg },
        { ".jpeg", Jpeg },
        { ".gif", "GIF87a"u8.ToArray() },
        { ".gif", "GIF89a"u8.ToArray() },
        { ".doc", OldOffice },
        { ".xls", OldOffice },
        { ".docx", Archive("[Content_Types].xml", "word/document.xml") },
        { ".xlsx", Archive("[Content_Types].xml", "xl/workbook.xml") },
        // D6: part names in capitals
        { ".xlsx", Archive("[CONTENT_TYPES].XML", "XL/WORKBOOK.XML") }
    };

    [Theory]
    [MemberData(nameof(Passing))]
    public void AFileWhoseBytesMatchItsExtensionsRulePasses(string extension, byte[] content)
    {
        using var stream = new MemoryStream(content);

        FileContentRules.Passes(extension, stream).ShouldBeTrue();
    }

    public static TheoryData<string, byte[]> Failing => new()
    {
        // D4: shorter than the rule's first bytes
        { ".pdf", "%PDF"u8.ToArray() },
        { ".png", Png[..7] },
        // D3: the wrong family
        { ".pdf", [0x4D, 0x5A, 0x90, 0x00] },
        { ".png", Jpeg },
        { ".jpg", Png },
        { ".jpeg", Png },
        { ".gif", "GIF90a"u8.ToArray() },
        { ".doc", Archive("[Content_Types].xml", "word/document.xml") },
        { ".xls", "%PDF-1.7"u8.ToArray() },
        { ".docx", "%PDF-1.7"u8.ToArray() },
        { ".xlsx", OldOffice },
        // D5: an archive missing a required part, a plain archive, and a ZIP header with no list of parts after it
        { ".docx", Archive("[Content_Types].xml") },
        { ".docx", Archive("word/document.xml") },
        { ".xlsx", Archive("[Content_Types].xml") },
        { ".xlsx", Archive("xl/workbook.xml") },
        { ".xlsx", Archive("[Content_Types].xml", "word/document.xml") },
        { ".docx", Archive("notes.txt") },
        { ".docx", [0x50, 0x4B, 0x03, 0x04, 0x00, 0x00, 0x00, 0x00] },
        // an extension with no rule, whatever the bytes
        { ".txt", "%PDF-1.7"u8.ToArray() },
        { "", "%PDF-1.7"u8.ToArray() }
    };

    [Theory]
    [MemberData(nameof(Failing))]
    public void AFileWhoseBytesDoNotMatchItsExtensionsRuleFails(string extension, byte[] content)
    {
        using var stream = new MemoryStream(content);

        FileContentRules.Passes(extension, stream).ShouldBeFalse();
    }

    public static TheoryData<string, byte[]> AnyOutcome => new()
    {
        { ".pdf", "%PDF-1.7"u8.ToArray() },
        { ".png", Jpeg },
        { ".docx", Archive("[Content_Types].xml", "word/document.xml") },
        { ".docx", [0x50, 0x4B, 0x03, 0x04, 0x00, 0x00, 0x00, 0x00] }
    };

    /// <summary>The upload reads the content again for its checksum, from the start, whether the rule passed or not.</summary>
    [Theory]
    [MemberData(nameof(AnyOutcome))]
    public void TheContentIsLeftAtItsStart(string extension, byte[] content)
    {
        using var stream = new MemoryStream(content) { Position = 3 };

        _ = FileContentRules.Passes(extension, stream);

        stream.Position.ShouldBe(0);
    }

    /// <summary>A stream someone has already read from is still checked from its first byte.</summary>
    [Fact]
    public void TheRuleReadsTheContentFromItsStart()
    {
        using var stream = new MemoryStream("%PDF-1.7"u8.ToArray()) { Position = 3 };

        FileContentRules.Passes(".pdf", stream).ShouldBeTrue();
    }

    /// <summary>
    /// A ZIP archive holding one empty part per name in <paramref name="parts"/>, each dated the same day, so the same
    /// parts always give the same bytes (the test runner names each case by its data).
    /// </summary>
    private static byte[] Archive(params string[] parts)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var part in parts)
            {
                archive.CreateEntry(part).LastWriteTime = new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero);
            }
        }

        return stream.ToArray();
    }
}
