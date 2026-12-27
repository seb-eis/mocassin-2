// SPDX-License-Identifier: MIT

//! The `batch --jobs` selector grammar, `@file` reader, and package-job validation.

use std::fs::File;
use std::io::Read;
use std::path::Path;

const MAX_SELECTOR_FILE_BYTES: u64 = 1_048_576;
const MAX_JOB_ID: u32 = 99_999;
const MAX_EXPANDED_IDS: usize = MAX_JOB_ID as usize;

/// A parsed selector before package membership is known.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ParsedSelector {
    /// Whether `all` selected every package job.
    pub all: bool,
    /// Explicit ids gathered from the expression or file (not yet normalized).
    pub ids: Vec<u32>,
}

/// Parses the selector syntax, including reading an `@file`.
///
/// # Errors
///
/// Returns a user-facing message when the expression or file is malformed, empty, oversized, or unreadable.
pub fn parse(raw: &str) -> Result<ParsedSelector, String> {
    if let Some(path) = raw.strip_prefix('@') {
        if path.is_empty() {
            return Err("the job selector `@` needs a file path".to_owned());
        }
        return parse_file(Path::new(path));
    }
    parse_expression(raw, MAX_EXPANDED_IDS)
}

/// Validates the parsed selector against the package job ids and returns sorted, unique ids.
///
/// # Errors
///
/// Returns a user-facing message for an empty package, an empty selection, or an unknown/out-of-range id.
pub fn resolve(parsed: &ParsedSelector, package_ids: &[u32]) -> Result<Vec<u32>, String> {
    if package_ids.is_empty() {
        return Err("the package contains no jobs".to_owned());
    }
    if package_ids.iter().any(|id| !valid_job_id(*id)) {
        return Err("the package contains a job id outside 1..=99999".to_owned());
    }
    let mut known = package_ids.to_vec();
    known.sort_unstable();
    known.dedup();

    for id in &parsed.ids {
        if !known.binary_search(id).is_ok() {
            return Err(format!("job id {id} is not present in the package"));
        }
    }
    if parsed.all {
        return Ok(known);
    }
    let mut selected = parsed.ids.clone();
    normalize(&mut selected);
    if selected.is_empty() {
        return Err("the job selection is empty".to_owned());
    }
    Ok(selected)
}

fn parse_file(path: &Path) -> Result<ParsedSelector, String> {
    let metadata = std::fs::metadata(path)
        .map_err(|error| format!("cannot read selector file {}: {error}", path.display()))?;
    if !metadata.is_file() {
        return Err(format!(
            "the selector file {} is not a regular file",
            path.display()
        ));
    }
    let mut file = File::open(path)
        .map_err(|error| format!("cannot read selector file {}: {error}", path.display()))?;
    let mut bytes = Vec::new();
    file.by_ref()
        .take(MAX_SELECTOR_FILE_BYTES + 1)
        .read_to_end(&mut bytes)
        .map_err(|error| format!("cannot read selector file {}: {error}", path.display()))?;
    if bytes.len() as u64 > MAX_SELECTOR_FILE_BYTES {
        return Err(format!(
            "the selector file {} exceeds 1 MiB",
            path.display()
        ));
    }
    if bytes.starts_with(&[0xEF, 0xBB, 0xBF]) {
        bytes.drain(..3);
    }
    let text = std::str::from_utf8(&bytes)
        .map_err(|_| format!("the selector file {} is not valid UTF-8", path.display()))?;

    let mut parsed = ParsedSelector {
        all: false,
        ids: Vec::new(),
    };
    let mut remaining = MAX_EXPANDED_IDS;
    for (index, line) in text.lines().enumerate() {
        let line = line.trim();
        if line.is_empty() || line.starts_with('#') {
            continue;
        }
        let item = parse_expression(line, remaining).map_err(|message| {
            format!(
                "selector file {} line {}: {message}",
                path.display(),
                index + 1
            )
        })?;
        remaining = remaining.saturating_sub(item.ids.len());
        parsed.all |= item.all;
        parsed.ids.extend(item.ids);
    }
    if !parsed.all && parsed.ids.is_empty() {
        return Err(format!(
            "the selector file {} selects no jobs",
            path.display()
        ));
    }
    Ok(parsed)
}

fn parse_expression(raw: &str, max_ids: usize) -> Result<ParsedSelector, String> {
    let text = raw.trim();
    if text.is_empty() {
        return Err("the job selection is empty".to_owned());
    }
    if text == "all" {
        return Ok(ParsedSelector {
            all: true,
            ids: Vec::new(),
        });
    }

    let mut ids = Vec::new();
    for raw_item in text.split(',') {
        let item = raw_item.trim();
        if item.is_empty() {
            return Err("the job selection contains an empty item".to_owned());
        }
        let dash = item.find('-');
        if let Some(dash) = dash {
            if item[dash + 1..].contains('-') {
                return Err(format!("`{item}` is not a valid job range"));
            }
            let start_text = item[..dash].trim();
            let end_text = item[dash + 1..].trim();
            let start =
                parse_id(start_text).ok_or_else(|| format!("`{item}` is not a valid job range"))?;
            let end =
                parse_id(end_text).ok_or_else(|| format!("`{item}` is not a valid job range"))?;
            if start > end {
                return Err(format!("the job range `{item}` is descending"));
            }
            let length = usize::try_from(end - start + 1).unwrap_or(usize::MAX);
            if ids.len().saturating_add(length) > max_ids {
                return Err(format!(
                    "the job selection expands to more than {MAX_EXPANDED_IDS} ids"
                ));
            }
            ids.extend(start..=end);
        } else {
            let id =
                parse_id(item).ok_or_else(|| format!("`{item}` is not a valid 1-based job id"))?;
            if ids.len() >= max_ids {
                return Err(format!(
                    "the job selection expands to more than {MAX_EXPANDED_IDS} ids"
                ));
            }
            ids.push(id);
        }
    }
    Ok(ParsedSelector { all: false, ids })
}

fn parse_id(text: &str) -> Option<u32> {
    if text.is_empty() || !text.bytes().all(|byte| byte.is_ascii_digit()) {
        return None;
    }
    let id = text.parse::<u32>().ok()?;
    if id == 0 || id > MAX_JOB_ID {
        return None;
    }
    Some(id)
}

fn valid_job_id(id: u32) -> bool {
    (1..=MAX_JOB_ID).contains(&id)
}

fn normalize(ids: &mut Vec<u32>) {
    ids.sort_unstable();
    ids.dedup();
}

#[cfg(test)]
mod tests {
    use std::fs;
    use std::path::PathBuf;
    use std::sync::atomic::{AtomicU64, Ordering};

    use super::{ParsedSelector, parse, resolve};

    static COUNTER: AtomicU64 = AtomicU64::new(0);

    fn temp_file(name: &str, contents: &[u8]) -> PathBuf {
        let id = COUNTER.fetch_add(1, Ordering::Relaxed);
        let path = std::env::temp_dir().join(format!(
            "mocassin-cli-selector-{}-{id}-{name}",
            std::process::id()
        ));
        fs::write(&path, contents).expect("write selector file");
        path
    }

    fn package_ids() -> Vec<u32> {
        vec![1, 2, 3, 5, 6, 9]
    }

    fn resolved(raw: &str) -> Vec<u32> {
        let parsed = parse(raw).expect("parse");
        resolve(&parsed, &package_ids()).expect("resolve")
    }

    #[test]
    fn selector_accepts_ranges_lists_and_mixed_forms_and_sorts_unique() {
        assert_eq!(resolved("1-3"), vec![1, 2, 3]);
        assert_eq!(resolved("1,3,5"), vec![1, 3, 5]);
        assert_eq!(resolved("6,2-3,1"), vec![1, 2, 3, 6]);
        assert_eq!(resolved("9"), vec![9]);
    }

    #[test]
    fn selector_all_expands_to_every_package_job() {
        assert_eq!(resolved("all"), vec![1, 2, 3, 5, 6, 9]);
        assert!(
            resolve(
                &ParsedSelector {
                    all: true,
                    ids: Vec::new()
                },
                &[]
            )
            .is_err()
        );
    }

    #[test]
    fn selector_normalizes_duplicates_overlaps_and_adjacent_ranges() {
        assert_eq!(resolved("5,2,2"), vec![2, 5]);
        assert_eq!(
            resolve(&parse("1-2,3-4").expect("parse"), &[1, 2, 3, 4]).expect("resolve"),
            vec![1, 2, 3, 4]
        );
        assert_eq!(resolved("1,2,3"), vec![1, 2, 3]);
        let parsed = parse("5,2,2").expect("parse");
        assert_eq!(resolve(&parsed, &[2, 5]).expect("resolve"), vec![2, 5]);
    }

    #[test]
    fn selector_accepts_whitespace_around_items_and_dashes() {
        assert_eq!(resolved(" 1 , 3 "), vec![1, 3]);
        assert_eq!(resolved(" 1 - 3 "), vec![1, 2, 3]);
    }

    #[test]
    fn selector_rejects_empty_zero_negative_descending_multi_dash_trailing_comma_and_non_numeric() {
        for raw in [
            "", "   ", "0", "-1", "+1", "1-", "-2", "3-1", "1-2-3", "1,,2", "1,  ,2", "1,", "abc",
            "1.5", "ALL", "all,2", "1 2",
        ] {
            assert!(parse(raw).is_err(), "{raw:?}");
        }
    }

    #[test]
    fn selector_rejects_endpoints_above_99999_before_expansion() {
        assert!(parse("1-100000").is_err());
        assert!(parse("100000").is_err());
        assert!(parse("1-99999").is_ok());
    }

    #[test]
    fn selector_rejects_unknown_job_ids_and_empty_packages() {
        let parsed = parse("1,4").expect("parse");
        assert!(resolve(&parsed, &package_ids()).is_err());
        let parsed = parse("1").expect("parse");
        assert!(resolve(&parsed, &[]).is_err());
        assert!(
            resolve(
                &ParsedSelector {
                    all: false,
                    ids: Vec::new()
                },
                &package_ids()
            )
            .is_err()
        );
    }

    #[test]
    fn selector_file_ignores_blank_and_comment_lines_and_merges_lines() {
        let path = temp_file("lines", b"\xEF\xBB\xBF# header\n\n1-2\n 3, 5\n# tail\n9\n");
        let raw = format!("@{}", path.display());
        assert_eq!(resolved(&raw), vec![1, 2, 3, 5, 9]);
        let _ = fs::remove_file(path);
    }

    #[test]
    fn selector_file_rejects_missing_unreadable_non_utf8_oversized_and_nested_at() {
        assert!(parse("@/definitely/missing/selector.txt").is_err());
        let directory = std::env::temp_dir();
        assert!(parse(&format!("@{}", directory.display())).is_err());

        let invalid = temp_file("invalid-utf8", &[0xFF, 0xFE]);
        assert!(parse(&format!("@{}", invalid.display())).is_err());
        let _ = fs::remove_file(invalid);

        let oversized = temp_file("oversized", &vec![b'1'; 1_048_577]);
        assert!(parse(&format!("@{}", oversized.display())).is_err());
        let _ = fs::remove_file(oversized);

        let nested = temp_file("nested", b"@other.txt\n");
        assert!(parse(&format!("@{}", nested.display())).is_err());
        let _ = fs::remove_file(nested);

        assert!(parse("@").is_err());
    }

    #[test]
    fn selector_rejects_repeated_amplified_ranges_with_bounded_expansion() {
        assert!(parse("1-99999").is_ok());
        assert!(parse("1-99999,1-99999").is_err());
        assert!(parse("1-60000,1-60000").is_err());
        let amplified = temp_file("amplified", "1-99999\n".repeat(20_000).as_bytes());
        assert!(amplified.metadata().expect("metadata").len() < 1_048_576);
        assert!(parse(&format!("@{}", amplified.display())).is_err());
        let _ = fs::remove_file(amplified);
        let overlap = temp_file("overlap", b"1-60000\n1-60000\n");
        assert!(parse(&format!("@{}", overlap.display())).is_err());
        let _ = fs::remove_file(overlap);
    }

    #[test]
    fn selector_file_with_only_comments_is_empty() {
        let path = temp_file("empty", b"# comment\n\n");
        assert!(parse(&format!("@{}", path.display())).is_err());
        let _ = fs::remove_file(path);
    }
}
