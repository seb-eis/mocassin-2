# Internal development assets

`dev/` holds material that supports repository development but is not part of the published documentation site.

| Path | Purpose |
| --- | --- |
| [`docs/`](docs/README.md) | Internal engineering documentation: specifications, process, ADRs, development guides, and learnings |
| [`mocassin.containerfile`](mocassin.containerfile) | Reproducible development image with the pinned .NET, Rust, Python, and documentation toolchains |

Build the development image from the repository root:

```sh
podman build -f dev/mocassin.containerfile -t opencode:mocassin .
```

The image depends on the separately built `opencode:base` image. See
[`dev/docs/specifications/toolchain.md`](docs/specifications/toolchain.md) for the full toolchain and image
strategy.
