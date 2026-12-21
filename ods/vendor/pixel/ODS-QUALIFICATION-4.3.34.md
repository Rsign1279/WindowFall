# WindowFall-maintained Pixel 4.3.34 candidate

Functional source checkpoint: `66336e45e37dfc79ee4d7d24d28e460418abc806` in
the public WindowFall fork of ODS (`Rsign1279/WindowFall`). This record does not
claim an upstream Pixel or ODS release, or completed fleet acceptance.

Web Courier's hash-required dependency lock advances lxml_html_clean from 0.4.5
to 0.4.7. The version advances from 4.3.33 to 4.3.34 because the existing
installer rejects different source at the same version. OpenClaw, Node, direct
Courier dependencies, base-image digests, policies and trust anchors are
unchanged. Generated Pixel plugin version metadata follows the new source
version; plugin behavior is unchanged.

The baseline lock reproduced CVE-2026-141555. The patched lock audits clean with
pip-audit, and all 21 locked Linux x86_64 wheels for Python 3.11 download against
their required hashes. On Windows, where the lock does not cover tzlocal's extra
tzdata dependency, the same wheels installed without dependency resolution and
trafilatura extracted a local page. The `python-additional-runtime-pins` CI job
performs the complete hash-required Linux install and `pip check`.
Source packaging verification is recorded in the outer
`PIXEL-SOURCE-PROVENANCE.md`; installed acceptance is still pending.

Before accepting this release, run official Linux/WSL and native macOS upgrades,
verify the installed source and dependency versions, and exercise an enabled
Courier search/fetch journey through Portal. Test failure recovery as well as
successful switching. The release remains a candidate until that evidence is
recorded. No qualification signature or private upstream source was used.
