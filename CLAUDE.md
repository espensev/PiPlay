# PiPlay repository rules

Read [`docs/AGENTS.md`](docs/AGENTS.md), [`docs/PiPlay_Product_Engineering_Spec.md`](docs/PiPlay_Product_Engineering_Spec.md), and [`docs/DECISIONS.md`](docs/DECISIONS.md) before changing code. Keep behavior claims tied to source/tests; do not add status prose or approval steps.

## Verification

```powershell
pwsh -NoProfile -File .\scripts\Test-LocalCI.ps1
```

When a local Windows CI guest runner is configured on the workstation, verify the committed `HEAD` in the isolated guest with `pwsh -NoProfile -File .\scripts\Invoke-GuestCI.ps1 -WaitSlot -Wait` (`-Check` probes availability; `-Status` reads the latest job).

For a deployed Stable check, set `PIPLAY_STABLE_ROOT` and pass it to `Publish-Stable.ps1`, `Verify-StableDeploy.ps1`, and `Test-UiSmoke.ps1`. Never use source or `bin` output as manual/release evidence. The user checks the final deployed result; scripts own intermediate verification.

For layout measurements, contrast ratios and off-screen renders of the real windows, run the UI review tool: `dotnet run --project tests/PiPlay.UiReview` ([`tests/PiPlay.UiReview/README.md`](tests/PiPlay.UiReview/README.md)). It is a review aid; nothing it prints is release evidence.

## Release stamps

`VERSION` is semantic version; `BUILD_NUMBER` is the publish counter. Exact-source Stable publishing requires committed stamps and a clean tree, creates `stable-vX.Y.Z-bN`, and verifies the deployed manifest before manual acceptance. `-AllowVersionBump` and `-AllowDirty` are diagnostic-only and never release evidence. Optional signing runs through `-SignScript` before manifest hashes.
