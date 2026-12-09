# Native script execution

Use the selected native engine and a zero-argument `main`. Paths are relative to the immutable run directory.

## Save and deliver

The task must have a user-confirmed script format. When unspecified, use `halcon_choose_script_format` and wait for an accepted native answer, or ask in Chat if unsupported. When the user explicitly chose the format in Chat, pass their literal words in `halcon_save_script.userFormatStatement`. Subsequent revisions reuse that task choice. Each source version records the choice provenance.

`halcon_save_script` saves `engine`, `name`, `script`, optional `dependencies`, and optional `defaultParameters` (a JSON object matching the script's top-of-script tunable defaults) as a version. Use `sourceFormat=body` for HALCON statements; .NET serializes a native HDevelop main while preserving comment asterisks. `sourceFormat=native` preserves a complete file. Each dependency has a file name and native source text. Use a new version to revise source. `halcon_read_script` reads the exact version.

## Parameterized scripts and fixed-script tuning

Every generated algorithm script (`.hdev` and `.hscript`) should separate tunable parameters from core algorithm logic:

1. **Top-of-script defaults**: Declare all tunable parameters with safe default values at the very top of `main`.
2. **Fault-tolerant external loader**: Immediately below the defaults, read `parameters.json` using `file_exists`, `try / read_dict ('parameters.json', 'convert_json_arrays_to', 'tuple_if_possible', ParamDict) / catch`, and per-key `get_dict_param (ParamDict, 'key_exists', ..., HasKey)` + `get_dict_tuple` + type validation (`tuple_is_int`/`tuple_is_real` for numbers, `tuple_is_string` and `!= 'HNULL'` for strings). If `parameters.json` is missing, malformed JSON, or lacks/corrupts a key, the script must not fail and must cleanly keep its top-of-script default value. Track `ParamSource` (`'external_file'`, `'default'`, or `'fallback_on_error'`) when helpful. See `halcon_get_template(name="parameterized", engine="hdev"|"hscript")`.
3. **Pass `defaultParameters` on save**: Pass the same default parameter keys/values to `halcon_save_script.defaultParameters`. Runs automatically merge `defaultParameters` with any per-run `parameters` overrides into a pretty-printed `parameters.json` inside the run directory and portable delivery ZIP.
4. **Fixed-script parameter tuning (`halcon_tune_parameters`)**: Once a script is approved and should remain unchanged, call `halcon_tune_parameters(sessionId, baseRunId, parameters)` to rerun the exact same `scriptVersionId`, inputs, confirmed selections, and outputs with merged parameter overrides (or `replaceAll=true`) without modifying script source.

`halcon_deliver_script` accepts exactly one of `scriptVersionId` or `runId`. It returns a native source plus a complete portable directory/ZIP. Link both in Chat, and mention the delivered `parameters.json` (`parameters_file`) when present. Keep all adjacent files and execute with that directory as the working directory. Input copies, relative input pointers, parameters and selection objects are included for prepared/completed runs. Absolute source paths and known missing literal inputs are rejected. Dynamic paths still require actual execution verification.

For an unexecuted script that needs bindings, use `halcon_prepare_script` with the same inputs, selections, parameters and output declarations as `halcon_run_script`. Poll until `not_executed`, then deliver by runId. No algorithm statements are executed during preparation. A self-contained source needing no input snapshots can be delivered directly by version.

## Bind inputs and selections

`halcon_run_script` takes a saved `scriptVersionId` and optional `variant` (`"auto"` default, `"standard"`, or `"xl"`). In `"auto"` mode, any image exceeding `32768 px` (`requires_xl: true`) automatically routes to HALCON XL (`HDevEngine XL` / `halconxl.dll`), and HDevelop runs that fail due to Standard coordinate/size limits automatically retry on HALCON XL. Because MVTec HALCON 26.11 does not ship an XL build of `HScriptEngine`, XL execution requires `engine="hdev"` (requesting XL with `hscript` returns `xl_hscript_unsupported`).

Pass a stable `requestId` when continuing an interaction or retrying a tool call.
The same ID and arguments return the same run; changed arguments with that ID
return `idempotency_conflict`. New intentional runs use a new ID. The run and
deduplication record are committed together before starting the worker.

- `inputs` is a list of named bindings. Each has `name`, `kind` and `id`. Kind `image` uses an imported image ID. Kind `file` uses a `halcon_import_file` asset ID. Kind `artifact` uses the declared artifact name as `id` and also provides its `runId`.
- `selections` provides a free-form binding name, selection ID and confirmed revision. This binds the same geometry to the current algorithm's meaning.
- `parameters` is saved as JSON. `outputs` names the files the script will create.

The worker writes the following inputs before calling the native main.

| File | Contents |
| --- | --- |
| `inputs.tup` | Alternating binding names and local file names. |
| `input-NAME.tup` | The local file name for the named input. Read with `read_tuple`, then `read_image`, `read_object`, or the matching file operator. |
| `inputs.json` | Full input metadata and hashes. |
| `binding-NAME.hobj` | A HALCON region representing the point, line, polygon or rectangular selection. |
| `binding-NAME.tup` | Shape, row, column, angle, half-width, half-height, followed by polygon/line row-column pairs. |
| `references.json` | Selection snapshots and legacy ROI references. |
| `parameters.json` | Submitted algorithm parameters. |
| `image.tup` | The first image's local file name, retained for simple scripts. |

Avoid declaring output or procedure names that collide with generated input or binding files. A run fixes the original input hashes, source version, bindings and parameters.

## Outputs and presentation

Declare each `output` by `name` and `type`.

- `tuple` uses `write_tuple` and preserves integers, real values and strings in the tool result.
- `image` uses a native image file. Its display preview is generated separately.
- `region` or `xld` uses `write_object`. `overlayOn` can name an input image binding. The first image is the default overlay background.
- For numbered overlays, set `labelRows` and `labelColumns` to declared numeric tuple outputs. Labels use original image coordinates; `_items` preserves their run-specific identities. XLD contour segment counts are separate from the number of detected objects. Rendering never changes the numeric outputs.
- `series` uses a numeric tuple written to a `.tup` file and gets a curve preview. Values remain in the structured result.
- `model` or `file` persists the declared file without image conversion.

`halcon_present_result` returns numeric data and display images. Each preview identifies its originating output file. Mention the run and output/item identifier when discussing feedback. Native handles are not persistent output values.

## Execution and export

Poll `halcon_get_run`, cancel with `halcon_cancel_run`. A completed run may contain empty results. `halcon_evaluate_run` accepts explicit numeric checks and an optional position check naming row/column outputs and an imported JSON reference asset. References use an `expected` array of row/column objects; `image_sha256`, when supplied, must match a bound original. One-to-one matching reports missed, false-positive and duplicate detections. Verification remains separate from execution. A `passed` report applies only to its recorded criteria and output semantics.

`halcon_export_project` creates a replayable archive for a completed run, with inputs, source, dependencies, model snapshots, parameters and a standalone runner. Direct native execution uses the delivered relative input files. The runner regenerates the binding files from the captured job.

The bundled matching templates accept explicit confirmed rectangles as references. A reference can belong to another imported image. Search and exclusion use the reported model reference point. Optional `darkThreshold` refines detected positions to foreground centroids for dark-on-light objects.

