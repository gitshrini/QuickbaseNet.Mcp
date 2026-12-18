using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace QuickbaseNet.Mcp;

/// <summary>Moves file attachments between Quickbase and tool results.</summary>
internal static class FileContent
{
    /// <summary>Largest file get_file returns or preview_attach_file accepts. Tool results go into the model's context.</summary>
    public const int MaxBytes = 1024 * 1024;

    private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Resolves a file field the caller may see.</summary>
    public static SchemaField FileField(TableSchema schema, string field)
    {
        var resolved = schema.Resolve(field);
        return resolved.Type == "file"
            ? resolved
            : throw new McpException($"{resolved.Label} is a {resolved.Type} field, not a file field.");
    }

    /// <summary>Reads a record's attachment metadata, or throws when the record does not exist.</summary>
    public static async Task<FileAttachment?> AttachmentAsync(QuickbaseClient client, TableSchema schema, long recordId, SchemaField field, CancellationToken cancellationToken)
    {
        var page = await client.Records.QueryAsync(new RecordQuery
        {
            From = schema.TableId,
            Select = [3, field.Fid],
            Where = Filter.Fid(3).Is(recordId),
        }, cancellationToken).ConfigureAwait(false);

        return page.Records.Count == 0
            ? throw new McpException($"No record has Record ID# {recordId.ToString(CultureInfo.InvariantCulture)} in {schema.Name}.")
            : page.Records[0].GetFile(field.Fid);
    }

    /// <summary>File contents as text when they are UTF-8, otherwise as base64.</summary>
    public static void Write(JsonObject result, byte[] content)
    {
        if (AsText(content) is { } text)
        {
            result["text"] = text;
        }
        else
        {
            result["content_base64"] = Convert.ToBase64String(content);
        }
    }

    /// <summary>Decodes the content the model passed, from exactly one of text and base64.</summary>
    public static byte[] Read(string? text, string? contentBase64)
    {
        if ((text is null) == (contentBase64 is null))
        {
            throw new McpException("Pass exactly one of text and content_base64.");
        }

        byte[] bytes;
        if (text is not null)
        {
            bytes = Encoding.UTF8.GetBytes(text);
        }
        else
        {
            try
            {
                bytes = Convert.FromBase64String(contentBase64!.Trim());
            }
            catch (FormatException)
            {
                throw new McpException("content_base64 is not valid base64.");
            }
        }

        return bytes.Length > MaxBytes
            ? throw new McpException($"The file is over {Size(MaxBytes)}, the most this server attaches.")
            : bytes;
    }

    /// <summary>A byte count for people.</summary>
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.#} MB"),
    };

    // Control characters other than tab and line breaks mean a binary file that happens to decode.
    private static string? AsText(byte[] content)
    {
        string text;
        try
        {
            text = s_strictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        return text.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n')) ? null : text;
    }
}
