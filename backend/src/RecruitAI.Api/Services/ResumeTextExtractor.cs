using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace RecruitAI.Api.Services;

public sealed class InvalidResumeException(string message) : Exception(message);

/// <summary>Reads plain text from PDF and TXT resumes.</summary>
public static partial class ResumeTextExtractor
{
    public static readonly string[] AllowedExtensions = [".pdf", ".txt", ".md"];
    public const long MaxFileBytes = 2 * 1024 * 1024;

    public static async Task<string> ExtractAsync(string fileName, Stream stream, CancellationToken ct)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            throw new InvalidResumeException($"{fileName}: only PDF and TXT resumes are supported.");

        string text;
        if (ext == ".pdf")
        {
            // PdfPig needs a seekable stream.
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            try
            {
                using var pdf = PdfDocument.Open(buffer);
                var sb = new StringBuilder();
                foreach (var page in pdf.GetPages())
                    sb.AppendLine(string.Join(" ", page.GetWords().Select(w => w.Text)));
                text = sb.ToString();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidResumeException($"{fileName}: this PDF could not be read.");
            }
        }
        else
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = await reader.ReadToEndAsync(ct);
        }

        text = Clean(text);
        if (text.Length < 50)
            throw new InvalidResumeException(
                $"{fileName}: no readable text found. Scanned/image-only PDFs are not supported.");
        return text;
    }

    public static string Clean(string text) =>
        MultipleSpaces().Replace(text.Replace("\r", ""), " ").Trim();

    /// <summary>"priya_sharma-resume.pdf" -> "Priya Sharma Resume" (replaced later by the AI's name).</summary>
    public static string NameFromFile(string fileName)
    {
        var raw = Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ').Replace('-', ' ').Trim();
        if (raw.Length == 0) return "Candidate";
        return string.Join(' ', raw.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultipleSpaces();
}
