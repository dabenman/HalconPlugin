# HALCON Plugin 0.3.7

Chat-led HALCON algorithm development for local Codex. The package contains an
adaptive Skill, official C# MCP server, ASP.NET Core one-shot selection app,
native HScript / HDevEngine workers and a standalone replay runner.

See [installation and usage](plugin/README.zh-TW.md) and
[current acceptance evidence](docs/ACCEPTANCE-v0.3.1.zh-TW.md).

```powershell
dotnet restore
dotnet build --no-restore
dotnet test --no-restore
pwsh -File scripts/Package.ps1
```

Distribution: `dist/halcon-plugin-0.3.7-win-x64.zip`.
Local marketplace: `dist/marketplace`.

Native tests require Windows x64, HALCON Standard 26.11.1 and its license.
Set `HALCON_ACCEPTANCE_IMAGE` to the original MVTec `examples/images/clip.png`,
`HALCON_TEST_ARTIFACTS` to a writable evidence directory, and
`HALCON_STRESS_RUNS=100` for the full per-engine stability check.

A task owns immutable source versions, inputs, visual answers and run snapshots.
Selections have stable identities and generic names; their algorithmic meaning
is bound per execution. Delivered files live separately from temporary tasks.
Version 1 session records and replay manifests remain readable.

