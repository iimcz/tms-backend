namespace tms_backend.Catalogue.CollectiveAccess.Models;

/// <summary>Well-known CollectiveAccess bundle codes used by the clients.</summary>
public static class BundleCodes
{
    public const string OccurrenceLabel = "ca_occurrences.preferred_labels";
    public const string OccurrenceLeftId = "ca_occurrences_x_occurrences.occurrence_left_id";
    public const string OccurrenceRightId = "ca_occurrences_x_occurrences.occurrence_right_id";
    public const string RelatedObjectId = "ca_objects_x_occurrences.object_id";
    public const string RelatedOccurrenceId = "ca_objects_x_occurrences.occurrence_id";
    public static readonly string ObjectLabel = "ca_objects.preferred_labels";
    public static readonly string ObjectId = "ca_objects.object_id";
    public static readonly string ObjectDescription = "ca_objects.description";
    public static readonly string ObjectDate = "ca_objects.date";
    public static readonly string ObjectInternalNote = "ca_objects.internal_notes";
    public static readonly string ObjectFilledOutBy = "ca_objects.filled_out_by";
    public static readonly string ObjectPhysicalObjectType = "ca_objects.physical_object_type";
    public static readonly string ObjectCountryOfOrigin = "ca_objects.country_of_origin";
    public static readonly string ObjectEAN = "ca_objects.ean";
    public static readonly string ObjectISBN = "ca_objects.isbn";
    public static readonly string ObjectCondition = "ca_objects.condition";
    public static readonly string ObjectLocation = "ca_objects.location";
    public static readonly string ObjectSize = "ca_objects.size";
    public static readonly string ObjectOwner = "ca_objects.owner";
    public static readonly string ObjectDigitalObjectType = "ca_objects.digital_object_type";
    public static readonly string ObjectFormat = "ca_objects.format";
    public static readonly string ObjectVersion = "ca_objects.version_do";
    public static readonly string ObjectMediaInfoReport = "ca_objects.quality";
    public static readonly string ObjectFileName = "ca_objects.file_name";
    public static readonly string ObjectFileSize = "ca_objects.file_size";
    public static readonly string ObjectRepoObjectId = "ca_objects.fedora_url";
}

/// <summary>CollectiveAccess table names used in queries.</summary>
public static class Tables
{
    public static readonly string Objects = "ca_objects";
    public const string Occurrences = "ca_occurrences";
    public const string OccurrenceRelationships = "ca_occurrences_x_occurrences";
    public const string ObjectOccurrenceRelationships = "ca_objects_x_occurrences";
}

/// <summary>CollectiveAccess occurrence type names (digital objects, works, ...).</summary>
public static class Types
{
    public static readonly string DigitalObject = "digital_object";
    public const string Work = "work";
    public const string WorkVersion = "work_version";
    public const string Paratext = "paratext";
}
