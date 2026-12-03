namespace QuickbaseNet.Mcp;

/// <summary>Groups Quickbase field types by how they can be filtered and written.</summary>
public enum FieldKind
{
    /// <summary>Text, email, URL, phone and single-choice fields.</summary>
    Text,

    /// <summary>Numeric, currency, percent, rating, duration and Record ID# fields.</summary>
    Number,

    /// <summary>Date fields.</summary>
    Date,

    /// <summary>Date/time fields.</summary>
    DateTime,

    /// <summary>Checkbox fields.</summary>
    Checkbox,

    /// <summary>Multi-select text fields.</summary>
    List,

    /// <summary>User and list-user fields.</summary>
    User,

    /// <summary>Files, addresses, buttons and other types with no filtering beyond blank checks.</summary>
    Other,
}

internal static class FieldKinds
{
    public static FieldKind Of(string fieldType) => fieldType switch
    {
        "text" or "text-multiple-choice" or "text-multi-line" or "rich-text" or "email" or "url" or "phone" => FieldKind.Text,
        "numeric" or "currency" or "percent" or "rating" or "duration" or "recordid" => FieldKind.Number,
        "date" => FieldKind.Date,
        "timestamp" => FieldKind.DateTime,
        "checkbox" => FieldKind.Checkbox,
        "multitext" => FieldKind.List,
        "user" or "multiuser" => FieldKind.User,
        _ => FieldKind.Other,
    };
}
