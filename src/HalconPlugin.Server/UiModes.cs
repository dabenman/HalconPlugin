namespace HalconPlugin;

public sealed record UiModeDefinition(
    string Id,
    string Name,
    string Description,
    string WhenToUse,
    int MinImages,
    string[] DefaultOperations,
    string[] SupportedOptions);

public static class UiModeRegistry
{
    static readonly UiModeDefinition[] Modes =
    [
        new(
            Id: "single",
            Name: "Single Canvas Editor",
            Description: "Standard single-image ROI editor with guided purpose slots or freeform selections.",
            WhenToUse: "Default for 1 image, or simple freeform/guided selection when multi-image comparison is not needed.",
            MinImages: 1,
            DefaultOperations: ["rectangle", "rotated_rectangle", "polygon", "point", "line", "image", "answer"],
            SupportedOptions: []),
        new(
            Id: "filmstrip",
            Name: "Multi-Image Filmstrip",
            Description: "Main canvas with a bottom thumbnail strip showing per-image ROI counts, completion badges, and quick next/previous navigation.",
            WhenToUse: "Annotating defects, OK/NG samples, or per-image ROIs across 2 or more independent images (e.g., Variation Model, blister/PCB anomaly sets).",
            MinImages: 2,
            DefaultOperations: ["rectangle", "rotated_rectangle", "polygon", "point", "line", "answer"],
            SupportedOptions: []),
        new(
            Id: "split",
            Name: "Side-by-Side Reference vs Target Split View",
            Description: "Dual canvas with the Reference/Golden image pinned on the left, switchable Target image(s) on the right, and optional synchronized zoom/pan.",
            WhenToUse: "Cross-image Golden template teaching + Target search/exclude regions, front/back comparison, or visual reference-to-target alignment.",
            MinImages: 2,
            DefaultOperations: ["rectangle", "rotated_rectangle", "polygon", "point", "line", "answer"],
            SupportedOptions: ["referenceImageId"]),
        new(
            Id: "pairs",
            Name: "Corresponding Point Pairs",
            Description: "Dual canvas guiding alternating Left -> Right point placement (P1 <-> P1', P2 <-> P2', ...) with color-coded badges and a paired coordinates table.",
            WhenToUse: "Multi-camera mosaicking/stitching (proj_match_points), stereo correspondence, or homography point matching across two views.",
            MinImages: 2,
            DefaultOperations: ["point", "answer"],
            SupportedOptions: ["minPairs"]),
        new(
            Id: "stack",
            Name: "Aligned Multi-Light / Multi-Exposure Layer Stack",
            Description: "Single aligned coordinate canvas with instant layer switcher pills and blend slider; ROIs drawn on any layer apply to the entire aligned stack.",
            WhenToUse: "Photometric stereo (4 directional lights), brightfield/darkfield illumination pairs, or multi-exposure HDR where multiple aligned images share one ROI.",
            MinImages: 2,
            DefaultOperations: ["rectangle", "rotated_rectangle", "polygon", "point", "line", "answer"],
            SupportedOptions: ["sharedRoi", "layerLabels"]),
        new(
            Id: "review",
            Name: "Detection Bounding-Box Review & Triage",
            Description: "Interactive overlay of detected bounding boxes where the user clicks any box to mark False Positive vs Confirmed defect, zooms to inspect each box, and draws new boxes for Missed defects.",
            WhenToUse: "After running a defect/object detection script when the user wants to review detections, mark false positives (誤判), or add missed defect boxes (漏抓) so the AI can refine parameters or rules.",
            MinImages: 1,
            DefaultOperations: ["rectangle", "rotated_rectangle", "polygon", "point", "answer"],
            SupportedOptions: ["reviewRunId", "reviewBoxes"])
    ];

    static readonly Dictionary<string, UiModeDefinition> ById =
        Modes.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

    public static UiModeDefinition[] All => Modes;

    public static UiModeDefinition Resolve(string? id)
    {
        string key = string.IsNullOrWhiteSpace(id) ? "single" : id.Trim().ToLowerInvariant();
        return ById.TryGetValue(key, out var mode)
            ? mode
            : throw new PluginException("invalid_ui_mode",
                $"Unsupported uiMode '{id}'. Supported modes: {string.Join(", ", Modes.Select(m => m.Id))}.");
    }
}
