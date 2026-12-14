# Security

No production release is currently supported. Report suspected vulnerabilities privately to the repository maintainer; use GitHub private vulnerability reporting if enabled. Do not post live credentials, exploit details or private data in public issues. A dedicated reporting channel and supported-version policy are required before public release.

Security boundaries: local-only game endpoints by default; explicit device pairing and revocation; validated game commands; no remote desktop shell or arbitrary code execution; sensitive actions require configured authorization; secrets must not enter logs or source control.

Game runtime authentication is not proof of an unmodified game client.
