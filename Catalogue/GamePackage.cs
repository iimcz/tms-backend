namespace tms_backend.Catalogue;

/// <summary>
/// A game package as known by the catalogue. Deliberately minimal - it will be expanded as the
/// remote store's metadata format is settled. Instances are sent to target PCs as JSON strings
/// (see the TmsAgent RPC contract), so this must stay serialization-friendly.
/// </summary>
public sealed record GamePackage(string Id, string Name);

/// <summary>
/// A kiosk as known by the catalogue; mirrors the string-only Id of the RPC Kiosk. Game package
/// metadata also references its kiosk, so kiosks are reachable two ways - this record is the
/// catalogue-side view.
/// </summary>
public sealed record Kiosk(string Id);
