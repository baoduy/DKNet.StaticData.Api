using System.Collections.Frozen;
using System.IO.Compression;

namespace DKNet.StaticData.AppServices.Features.Files;

/// <summary>
///     The content rule of each file type the service can store (design <c>03-integration.md</c>, Flow 1 check 9;
///     ADR-0022): the first bytes a file must start with and, for a <c>.docx</c> or <c>.xlsx</c>, the part names its
///     ZIP archive must list. Only these extensions can be allowed.
/// </summary>
public static class FileContentRules
{
    #region Fields

    private static readonly byte[] OldOfficeHeader = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static readonly byte[] ZipHeader = [0x50, 0x4B, 0x03, 0x04];
    private const string OfficePartList = "[Content_Types].xml";

    private static readonly FrozenDictionary<string, Rule> Rules = new Dictionary<string, Rule>
    {
        [".pdf"] = new(["%PDF-"u8.ToArray()]),
        [".png"] = new([[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]]),
        [".jpg"] = new([[0xFF, 0xD8, 0xFF]]),
        [".jpeg"] = new([[0xFF, 0xD8, 0xFF]]),
        [".gif"] = new(["GIF87a"u8.ToArray(), "GIF89a"u8.ToArray()]),
        [".doc"] = new([OldOfficeHeader]),
        [".xls"] = new([OldOfficeHeader]),
        [".docx"] = new([ZipHeader], OfficePartList, "word/document.xml"),
        [".xlsx"] = new([ZipHeader], OfficePartList, "xl/workbook.xml")
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly int LongestHeader = Rules.Values.SelectMany(r => r.Headers).Max(h => h.Length);

    #endregion

    #region Properties

    /// <summary>The extensions that have a content rule, each with its dot, in lowercase.</summary>
    public static IReadOnlyCollection<string> Extensions => Rules.Keys;

    #endregion

    #region Methods

    /// <summary>
    ///     Whether <paramref name="content" /> passes the content rule of <paramref name="extension" />, matched ignoring
    ///     case. A file shorter than its rule's first bytes, an extension with no rule, and a <c>.docx</c> or
    ///     <c>.xlsx</c> whose list of parts cannot be read all fail. Only the archive's list of part names is read;
    ///     no part is extracted or decompressed. <paramref name="content" /> is left at position 0.
    /// </summary>
    /// <param name="extension">The file name's extension, with its dot.</param>
    /// <param name="content">The buffered upload; it must be seekable.</param>
    public static bool Passes(string extension, Stream content)
    {
        if (!Rules.TryGetValue(extension, out var rule))
        {
            return false;
        }

        try
        {
            content.Position = 0;
            var header = new byte[LongestHeader];
            var read = content.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            return rule.Headers.Any(h => header.AsSpan(0, read).StartsWith(h)) && HoldsParts(content, rule.Parts);
        }
        finally
        {
            content.Position = 0;
        }
    }

    /// <summary>Whether the ZIP archive in <paramref name="content" /> lists every one of <paramref name="parts" />.</summary>
    private static bool HoldsParts(Stream content, string[] parts)
    {
        if (parts.Length == 0)
        {
            return true;
        }

        try
        {
            content.Position = 0;
            using var archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            var names = archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return parts.All(names.Contains);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    #endregion

    /// <param name="Headers">The first bytes a file may start with; one of them must match.</param>
    /// <param name="Parts">The part names a ZIP archive must list; none for a type that is not an archive.</param>
    private sealed record Rule(byte[][] Headers, params string[] Parts);
}
