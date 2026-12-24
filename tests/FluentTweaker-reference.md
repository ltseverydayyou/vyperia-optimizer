# FluentTweaker comparison (Windows optimizer)

The requested upstream repository was inspected on 2026-12-24 at [cc705d4](https://github.com/builtbybel/FluentTweaker/commit/cc705d4e08d22446deffc7ea403b740a037579fb). Its `Wintweak2.ini` and `Winappx.ini` were reviewed to identify gaps in Vyperia's existing catalogs. No upstream license file was present in that checkout, so no upstream implementation, descriptions, preselection logic, or database were copied. Independently authored settings use Vyperia's existing registry and Recovery engine. Package identifiers are exact factual identities; they are not wildcard removals.

Relevant Microsoft documentation:
- [Power Throttling policy](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-admx-power)
- [Windows AI policies including Recall](https://learn.microsoft.com/windows/client-management/mdm/policy-csp-windowsai)
- [Edge policy reference](https://learn.microsoft.com/deployedge/microsoft-edge-policies)
- [Edge new-tab preloading](https://learn.microsoft.com/deployedge/microsoft-edge-browser-policies/newtabpageprerenderenabled)
- [Edge data import upon launch](https://learn.microsoft.com/deployedge/microsoft-edge-policies/importoneachlaunch)
- [Edge default browser campaign](https://learn.microsoft.com/deployedge/microsoft-edge-policies/defaultbrowsersettingscampaignenabled)

Policy values are not throughput guarantees. Device support, edition, installed browser version, and other administrative policy may limit behavior. Risky global throttling, Recall availability, profile sign-in, and preference changes are opt-in. The old registry settings are preserved by Recovery. The debloat UI separates current-user removal and new-account provisioning; the latter cannot always be restored from local packages.

No unsafe shutdown timeout shortening, MMCSS registry changes promising universal gains, networking throttling hacks, or security/recovery disabling was imported. Do not copy upstream files until licensing permits it.
