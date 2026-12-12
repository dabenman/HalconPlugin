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

public record BatchItem(string ImageId, string? Expected = null, string? Label = null);
public record BatchItemOutcome(string ImageId, string ImageName, string? Label, string RunId, string State,
    string? Expected, string? Predicted, string Outcome, double? MetricValue, long ElapsedMs, string? Error = null);
public record ConfusionMatrix(int Tp, int Tn, int Fp, int Fn, int Unlabeled, int Errors,
    double? Accuracy, double? Precision, double? Recall, double? F1, double? OverkillRate, double? EscapeRate);
public record BatchEvaluationResult(string Id, string SessionId, string ScriptVersionId, JsonElement? Parameters,
    string MetricOutput, double NgThreshold, string NgDirection, int Total, int Completed, int Failed,
    double AvgMs, long MaxMs, long P95Ms, ConfusionMatrix ConfusionMatrix,
    BatchItemOutcome[] Items, BatchItemOutcome[] WorstCases, DateTimeOffset Created);

public record ParameterSweepAxis(string Name, JsonElement[] Values);
public record SweepCandidate(int Index, int Rank, bool IsPareto, int RobustNeighbors, string BatchId,
    JsonElement Parameters, ConfusionMatrix ConfusionMatrix, double AvgMs, long MaxMs, int Completed, int Failed);
public record ParameterSweepResult(string Id, string SessionId, string ScriptVersionId, string MetricOutput,
    double NgThreshold, string NgDirection, int TotalCombinations, int DatasetSize,
    SweepCandidate? Best, SweepCandidate[] ParetoFrontier, SweepCandidate[] Candidates, DateTimeOffset Created);
