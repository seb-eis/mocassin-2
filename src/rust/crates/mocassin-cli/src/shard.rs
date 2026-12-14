// SPDX-License-Identifier: MIT

//! The 1000-job shard contract and job-prefixed output names.

use std::path::{Component, Path, PathBuf};

const JOBS_PER_SHARD: u32 = 1000;
const MIN_WIDTH: usize = 4;
const WIDTH_LIMIT: u32 = 99_999;

/// The resolved output shard for one job.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Shard {
    /// The directory that contains the job-prefixed files.
    pub directory: PathBuf,
    /// The job-id prefix, zero-padded to the shard width.
    pub prefix: String,
    /// The nominal bucket name (`0000-0999`, ...).
    pub name: String,
}

/// Returns the uniform width for a package's largest job id.
#[must_use]
pub fn width(package_max_job_id: u32) -> usize {
    let digits = package_max_job_id.max(1).to_string().len();
    digits.max(MIN_WIDTH)
}

/// Returns the nominal shard range name for one job.
#[must_use]
pub fn range_name(job_id: u32, package_max_job_id: u32) -> String {
    let width = width(package_max_job_id);
    let bucket = job_id / JOBS_PER_SHARD;
    let start = bucket * JOBS_PER_SHARD;
    let end = start + JOBS_PER_SHARD - 1;
    format!("{start:0width$}-{end:0width$}")
}

/// Returns the zero-padded job prefix used for every file in the shard.
#[must_use]
pub fn job_prefix(job_id: u32, package_max_job_id: u32) -> String {
    let width = width(package_max_job_id);
    format!("{job_id:0width$}")
}

/// Resolves the shard directory from exactly one of `--io`/`--io-root`.
///
/// # Errors
///
/// Returns a message when both or neither location is supplied.
pub fn resolve(
    io: Option<&Path>,
    io_root: Option<&Path>,
    job_id: u32,
    package_max_job_id: u32,
) -> Result<Shard, String> {
    let name = range_name(job_id, package_max_job_id);
    let prefix = job_prefix(job_id, package_max_job_id);
    let directory = match (io, io_root) {
        (Some(directory), None) => directory.to_path_buf(),
        (None, Some(root)) => root.join(&name),
        (Some(_), Some(_)) => {
            return Err("--io and --io-root conflict".to_owned());
        }
        (None, None) => {
            return Err("a run needs --io <shard-dir> or --io-root <jobs-root>".to_owned());
        }
    };
    Ok(Shard {
        directory,
        prefix,
        name,
    })
}

/// The stream being redirected to a shard file.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Redirect {
    /// The human statistics dump.
    Stdout,
    /// The structured log.
    Log,
}

/// Validates a `--stdout`/`--log-file` name and returns the shard-relative file name.
///
/// The name must be one UTF-8 path component, start with `<prefix>-`, avoid every reserved job file, and not
/// collide with the other stream. Same-stream names are allowed and deduplicate in the writer.
///
/// # Errors
///
/// Returns a user-facing message for every rejected name.
pub fn validate_redirect(
    name: &Path,
    shard: &Shard,
    redirect: Redirect,
    other: Option<&Path>,
) -> Result<PathBuf, String> {
    let text = name
        .to_str()
        .ok_or_else(|| "the redirect name is not valid UTF-8".to_owned())?;
    let mut components = name.components();
    if !matches!(components.next(), Some(Component::Normal(_))) || components.next().is_some() {
        return Err(format!(
            "the redirect name \"{text}\" must be one bare file name in the shard"
        ));
    }
    if !text.starts_with(&format!("{}-", shard.prefix)) {
        return Err(format!(
            "the redirect name \"{text}\" must start with the job prefix {}-",
            shard.prefix
        ));
    }
    if text.contains('/') || text.contains('\\') || text == "." || text == ".." {
        return Err(format!(
            "the redirect name \"{text}\" must be one bare file name in the shard"
        ));
    }

    let reserved = [
        format!("{}-run.mcs", shard.prefix),
        format!("{}-prerun.mcs", shard.prefix),
        format!("{}-solver.json", shard.prefix),
        format!("{}-mmcfe.db", shard.prefix),
        format!("{}-run.mcs.bak", shard.prefix),
        format!("{}-prerun.mcs.bak", shard.prefix),
    ];
    if reserved.iter().any(|reserved| reserved == text) {
        return Err(format!(
            "the redirect name \"{text}\" is a reserved state or summary file"
        ));
    }
    let cross = match redirect {
        Redirect::Stdout => format!("{}-stderr.log", shard.prefix),
        Redirect::Log => format!("{}-stdout.log", shard.prefix),
    };
    if text == cross {
        return Err(format!(
            "the redirect name \"{text}\" is the other stream's log"
        ));
    }
    if let Some(other) = other
        && other.to_str() == Some(text)
    {
        return Err("--stdout and --log-file must name different files".to_owned());
    }
    Ok(PathBuf::from(text))
}

/// Checks that a value fits the published job-id range.
#[must_use]
pub fn valid_job_id(job_id: u32) -> bool {
    (1..=WIDTH_LIMIT).contains(&job_id)
}

#[cfg(test)]
mod tests {
    use std::path::{Path, PathBuf};

    use super::{
        Redirect, Shard, job_prefix, range_name, resolve, valid_job_id, validate_redirect, width,
    };

    fn shard() -> Shard {
        Shard {
            directory: PathBuf::from("/jobs/1000-1999"),
            prefix: "1500".to_owned(),
            name: "1000-1999".to_owned(),
        }
    }

    #[test]
    fn shard_for_999_is_0000_0999() {
        assert_eq!(range_name(999, 999), "0000-0999");
        assert_eq!(job_prefix(999, 999), "0999");
    }

    #[test]
    fn shard_for_1000_is_1000_1999() {
        assert_eq!(range_name(1000, 1000), "1000-1999");
        assert_eq!(job_prefix(1000, 1000), "1000");
    }

    #[test]
    fn shard_for_1001_stays_in_1000_1999() {
        assert_eq!(range_name(1001, 1001), "1000-1999");
        assert_eq!(job_prefix(1001, 1001), "1001");
    }

    #[test]
    fn sparse_1500_uses_1000_1999() {
        assert_eq!(range_name(1500, 1500), "1000-1999");
        assert_eq!(job_prefix(1500, 1500), "1500");
    }

    #[test]
    fn last_bucket_keeps_its_nominal_full_range() {
        assert_eq!(range_name(1500, 1500), "1000-1999");
        assert_eq!(range_name(99_999, 99_999), "99000-99999");
    }

    #[test]
    fn width_widens_uniformly_above_9999() {
        assert_eq!(width(999), 4);
        assert_eq!(width(9_999), 4);
        assert_eq!(width(10_000), 5);
        assert_eq!(range_name(999, 10_000), "00000-00999");
        assert_eq!(range_name(1000, 10_000), "01000-01999");
        assert_eq!(range_name(10_000, 10_000), "10000-10999");
        assert_eq!(job_prefix(999, 10_000), "00999");
    }

    #[test]
    fn file_prefix_uses_the_shard_width() {
        assert_eq!(job_prefix(1, 999), "0001");
        assert_eq!(job_prefix(1, 99_999), "00001");
    }

    #[test]
    fn resolve_uses_io_verbatim_or_io_root_plus_range() {
        let exact = resolve(Some(Path::new("/tmp/exact")), None, 1500, 1500).expect("exact");
        assert_eq!(exact.directory, Path::new("/tmp/exact"));
        assert_eq!(exact.prefix, "1500");

        let rooted = resolve(None, Some(Path::new("/jobs")), 1500, 1500).expect("rooted");
        assert_eq!(rooted.directory, Path::new("/jobs/1000-1999"));
        assert!(resolve(None, None, 1, 1).is_err());
    }

    #[test]
    fn reserved_and_cross_stream_redirect_names_are_rejected() {
        let shard = shard();
        for (name, kind) in [
            ("1500-run.mcs", Redirect::Stdout),
            ("1500-prerun.mcs", Redirect::Log),
            ("1500-solver.json", Redirect::Stdout),
            ("1500-mmcfe.db", Redirect::Log),
            ("1500-run.mcs.bak", Redirect::Stdout),
            ("1500-stderr.log", Redirect::Stdout),
            ("1500-stdout.log", Redirect::Log),
        ] {
            assert!(
                validate_redirect(Path::new(name), &shard, kind, None).is_err(),
                "{name}"
            );
        }
        assert!(
            validate_redirect(
                Path::new("1500-extra.log"),
                &shard,
                Redirect::Stdout,
                Some(Path::new("1500-extra.log"))
            )
            .is_err()
        );
    }

    #[test]
    fn traversal_and_absolute_redirect_names_are_rejected() {
        let shard = shard();
        for name in [
            ".",
            "..",
            "1500-a/b",
            "/1500-a",
            "C:\\1500-a",
            "1500-../x",
            "x-1500.log",
        ] {
            assert!(
                validate_redirect(Path::new(name), &shard, Redirect::Stdout, None).is_err(),
                "{name}"
            );
        }
    }

    #[test]
    fn same_stream_and_distinct_redirect_names_are_allowed() {
        let shard = shard();
        assert_eq!(
            validate_redirect(Path::new("1500-stdout.log"), &shard, Redirect::Stdout, None)
                .expect("same stream"),
            PathBuf::from("1500-stdout.log")
        );
        assert_eq!(
            validate_redirect(Path::new("1500-extra.log"), &shard, Redirect::Log, None)
                .expect("distinct"),
            PathBuf::from("1500-extra.log")
        );
    }

    #[test]
    fn job_ids_are_one_based_and_bounded() {
        assert!(valid_job_id(1));
        assert!(valid_job_id(99_999));
        assert!(!valid_job_id(0));
        assert!(!valid_job_id(100_000));
    }
}
