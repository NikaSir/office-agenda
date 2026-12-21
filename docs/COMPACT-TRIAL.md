# Compact distribution experiment

The stable 0.1.0 standalone package is unchanged. This branch builds a framework-dependent x64 single-file executable from the same commit, with no trimming and LatestPatch roll-forward. The required Microsoft.WindowsDesktop.App and Microsoft.NETCore.App versions are taken from the generated runtime configuration. Install the matching x64 .NET Desktop Runtime 10.0 patch or newer compatible patch; no SDK or automatic download is required.

CI runs the existing regression suite, captures both published settings interfaces and checks both packaged workers. The comparison script records package size, SHA-256, runtime requirements and sizes, ten settings-preview startup and memory measurements (p50/p95), a runtime-only launch and a missing-Desktop-Runtime diagnostic. The first observed launch is not a true cold system boot. The standalone ZIP made for the comparison uses the same compression algorithm as the compact ZIP; the existing standalone CI artifact remains unchanged.

Acceptance requires actual Windows/classic Outlook testing: normal launch and tray, calendar read and regular/recurring meetings, conference links, reminders, multiple monitors and DPI, session persistence, cold/warm normal launch and memory, and return to the standalone release. CI does not establish those outcomes. Do not merge or publish the experimental package until comparative acceptance, and do not start Launcher implementation before a positive conclusion.

The size target is ZIP <= 5 MB (decimal) or at least 90% reduction against the same-build standalone ZIP. Trial artifact names are not stable releases.
