using System.Text.Json;

namespace HalconPlugin;

public record TaskNote(string Summary, string[] Facts, string[] OpenQuestions, int Revision);
public record FileAsset(string Id, string Name, string Kind, string File, string Sha256, long Bytes);
public record InputBinding(string Name, string Kind, string Id, string? RunId = null);
public record JobInput(string Name, string Kind, string File, string Sha256, ImageInfo? ImageInfo = null,
    string? SourceId = null);
public record SelectionBinding(string Name, Roi Selection);
public record SelectionUse(string Name, string SelectionId, int Revision);
public record RunSubmission(string Id, string Fingerprint, string RunId);
public record SourceFile(string Name, string Text);
public record ScriptFormat(string Engine, string Source, string UserStatement);
public record ScriptVersion(string Id, string SessionId, string Name, string Engine, int Revision,
    string Sha256, SourceFile[] Dependencies, DateTimeOffset Created, ScriptFormat? Format = null,
    JsonElement? DefaultParameters = null);
public record UiModeOptions(string? ReferenceImageId = null, bool SharedRoi = false, int? MinPairs = null,
    string[]? LayerLabels = null, string[]? RoiPurposeImageIds = null,
    string? ReviewRunId = null, ReviewBox[]? ReviewBoxes = null);
public record ReviewBox(string Id, string ImageId, double Top, double Left, double Bottom, double Right,
    string? Label = null, string? Category = null, double? Score = null, string? Artifact = null);
public record ReviewDecision(string BoxId, string Status, string? Note = null);
public record ReviewFeedback(string? RunId, ReviewBox[] Confirmed, ReviewBox[] FalsePositives, RoiRevisionRef[] Missed);
public record RoiRevisionRef(string Id, int Revision);
public record RoiPurposeAssignment(string Purpose, RoiRevisionRef Selection);
public record RoiPairRef(string Name, RoiRevisionRef Left, RoiRevisionRef Right);
public record Interaction(string Id, string SessionId, string Question, string[] ImageIds,
    string[] Operations, string State, int Revision, RoiRevisionRef[]? Selections = null,
    string? Answer = null, string? SubmissionId = null, DateTimeOffset? Completed = null,
    string[]? SelectedImageIds = null, Roi[]? SelectionSnapshots = null,
    string[]? RoiPurposes = null, RoiPurposeAssignment[]? RoiAssignments = null,
    RoiRevisionRef[]? SupplementalSelections = null,
    string? UiMode = null, UiModeOptions? UiOptions = null, RoiPairRef[]? Pairs = null,
    ReviewFeedback? ReviewFeedback = null);
public record InteractionAnswer(string Id, int Revision, string SubmissionId, string State,
    RoiRevisionRef[] Selections, string[] ImageIds, string? Answer = null,
    RoiRevisionRef[]? SupplementalSelections = null, RoiPairRef[]? Pairs = null,
    ReviewDecision[]? ReviewDecisions = null);
public record DeliveryFile(string Name, string Path, string MimeType, long Bytes, string Sha256);
public record Delivery(string Id, string SessionId, string? ScriptVersionId, string? RunId,
    string ExecutionState, string Verification, DeliveryFile[] Files);
