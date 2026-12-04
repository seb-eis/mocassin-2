# Security Policy

## Supported versions

Until the project has releases, security fixes target the `main` branch. A released version is supported until
the next minor release, unless a release note says otherwise.

## Reporting a vulnerability

Do not open a public issue for a security problem. Use GitHub's private vulnerability reporting at
<https://github.com/seb-eis/mocassin-2/security/advisories/new>. Include a description, the affected commit or
version, reproduction steps, impact, and any suggested fix. Do not include secrets or personal data.

The owner acknowledges the report, investigates, and coordinates disclosure.

## Secrets

- Never commit tokens, private keys, customer data, or internal endpoints.
- Use the environment or a secret manager; keep `.env.example` free of real values.
- Run `./tools/verify.sh policy` before pushing. The secret scanner is a safety net, not a substitute for care.
- If a secret is committed, rotate it immediately; removing it from the latest commit is not enough.

## Dependency and supply-chain policy

- A new dependency needs a justification in the merge message's `Scope` or free text, or an ADR, and a licence
  check.
- Prefer the standard library and existing dependencies; pin versions where reproducibility matters.
- Review dependency updates; do not merge them blindly.
- Run the configured dependency gate (`cargo-deny` for Rust, the NuGet audit for .NET, and the repository policy
  checks). A new dependency must remain MIT-compatible unless the owner explicitly approves otherwise.

## Disclosure and incidents

Coordinate public disclosure with the owner and credit the reporter unless they ask otherwise. If a secret is
exposed, a gate is bypassed, or a bad change reaches `main`, follow the rollback rule in
[`dev/docs/process/workflow.md`](dev/docs/process/workflow.md), preserve evidence, and rotate credentials before
cleanup. See [`dev/docs/process/security.md`](dev/docs/process/security.md) for the agent threat model.
