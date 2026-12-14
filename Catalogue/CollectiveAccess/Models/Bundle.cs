namespace tms_backend.Catalogue.CollectiveAccess.Models;

/// <summary>One value of a CollectiveAccess bundle (preference id, locale, raw value).</summary>
public record BundleValue(
    int? Id,
    string Locale,
    string Value
);

/// <summary>A CollectiveAccess metadata bundle: code, data type, display name and its values.</summary>
public record Bundle(
    string Code,
    string DataType,
    string Name,
    IList<BundleValue> Values
);
