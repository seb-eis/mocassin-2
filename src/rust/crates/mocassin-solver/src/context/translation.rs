// SPDX-License-Identifier: MIT

//! Translated path-node geometry for symmetry-equivalent start buckets.
//!
//! The compiled direction path is stored relative to its representative start position. A direction mapped into
//! another, pure-translation-equivalent start bucket keeps the same relative displacement geometry:
//! `node_displacements[i] = x_i - x_0` (fractional P1 coordinates, including any integer cell offset). This
//! module reconstructs both the translated P1 position and the integer cell offset from the optional canonical
//! `structure.positions[].fractional` coordinates and the direction's `node_displacements`, and validates that the
//! supplied displacement is consistent with the direction's own representative path.

use mocassin_types::{JumpDirection, Position};

/// Fractional-coordinate matching tolerance on the periodic unit-cell lattice.
const FRACTIONAL_TOLERANCE: f64 = 1e-6;

/// One resolved path node: the canonical P1 position and the integer cell offset relative to the selected cell.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct TranslatedNode {
    /// The canonical P1 position index.
    pub position: u32,
    /// The relative cell offset `[a, b, c]` from the selected start cell.
    pub cell: [i32; 3],
}

/// Resolves one direction path node at a selected canonical P1 position.
///
/// Node `0` is always the selected position with a zero cell offset. For a representative start position
/// (`selected == direction.path[0].position`) the stored relative path encoding is used unchanged, which keeps
/// legacy packages without `fractional`/`node_displacements` working for normal starts. For any other selected
/// position the node is reconstructed from the selected position's fractional coordinate plus the node's
/// `node_displacements` entry.
///
/// Returns `Ok(None)` when the node index or a stored position is out of range, and `Err(reason)` when the
/// translated geometry is absent, inconsistent, or ambiguous.
pub(crate) fn node_geometry(
    positions: &[Position],
    selected_position: u32,
    direction: &JumpDirection,
    node: usize,
) -> Result<Option<TranslatedNode>, String> {
    if node >= direction.path.len()
        || positions.is_empty()
        || selected_position as usize >= positions.len()
    {
        return Ok(None);
    }
    if node == 0 {
        return Ok(Some(TranslatedNode {
            position: selected_position,
            cell: [0, 0, 0],
        }));
    }
    let Some(start) = direction.path.first() else {
        return Ok(None);
    };
    let representative = start[3];
    if representative < 0 || representative as usize >= positions.len() {
        return Ok(None);
    }
    if selected_position == representative as u32 {
        let encoding = direction.path[node];
        if encoding[3] < 0 || encoding[3] as usize >= positions.len() {
            return Ok(None);
        }
        return Ok(Some(TranslatedNode {
            position: encoding[3] as u32,
            cell: [encoding[0], encoding[1], encoding[2]],
        }));
    }
    let displacement = direction
        .node_displacements
        .get(node)
        .copied()
        .ok_or_else(|| "direction.node_displacements is absent".to_owned())?;
    let translated = translated_node(positions, selected_position, displacement)?;
    if translated.position as usize >= positions.len() {
        return Ok(None);
    }
    Ok(Some(translated))
}

/// Reconstructs one translated P1 node from a start position and fractional displacement.
///
/// # Errors
///
/// Returns a diagnostic string when the fractional coordinates are absent, incomplete, non-finite, non-canonical,
/// or the translated coordinate matches zero or several P1 positions or leaves the `i32` cell range.
pub(crate) fn translated_node(
    positions: &[Position],
    start_position: u32,
    displacement: [f64; 3],
) -> Result<TranslatedNode, String> {
    let start = positions
        .get(start_position as usize)
        .ok_or_else(|| format!("start P{start_position} is outside the structure"))?;
    let start_fractional = start
        .fractional
        .ok_or_else(|| "structure.positions[].fractional is absent".to_owned())?;
    if !all_finite(start_fractional) || !all_finite(displacement) {
        return Err("the translated P1 coordinate is not finite".to_owned());
    }
    let mut raw = [0.0_f64; 3];
    for axis in 0..3 {
        let value = start_fractional[axis] + displacement[axis];
        if !value.is_finite() {
            return Err("the translated P1 coordinate is not finite".to_owned());
        }
        raw[axis] = value;
    }

    let mut found: Option<TranslatedNode> = None;
    for (index, position) in positions.iter().enumerate() {
        let fractional = position
            .fractional
            .ok_or_else(|| "structure.positions[].fractional is incomplete".to_owned())?;
        for value in fractional {
            if !value.is_finite() {
                return Err("the translated P1 coordinate is not finite".to_owned());
            }
            if !(0.0..1.0).contains(&value) {
                return Err(format!(
                    "structure.positions[].fractional coordinate {value} is outside [0, 1)"
                ));
            }
        }
        if fractional_close(fractional, raw) {
            if found.is_some() {
                return Err("the translated P1 coordinate matches multiple positions".to_owned());
            }
            let mut cell = [0_i32; 3];
            for axis in 0..3 {
                let rounded = (raw[axis] - fractional[axis]).round();
                if !rounded.is_finite() || rounded < i32::MIN as f64 || rounded > i32::MAX as f64 {
                    return Err(
                        "the translated P1 coordinate is outside the integer cell range".to_owned(),
                    );
                }
                cell[axis] = rounded as i32;
            }
            found = Some(TranslatedNode {
                position: index as u32,
                cell,
            });
        }
    }
    found.ok_or_else(|| "no P1 position matches the translated coordinate".to_owned())
}

/// Validates every translated node of one cross-bucket start.
///
/// Returns `Err((node, reason))` for the first unresolved or absent path node.
pub(crate) fn validate_cross_start(
    positions: &[Position],
    direction: &JumpDirection,
    start_position: u32,
) -> Result<(), (usize, String)> {
    for node in 1..direction.path.len() {
        let displacement = direction
            .node_displacements
            .get(node)
            .copied()
            .ok_or_else(|| (node, "direction.node_displacements is absent".to_owned()))?;
        translated_node(positions, start_position, displacement)
            .map_err(|reason| (node, reason))?;
    }
    Ok(())
}

/// Validates that each displacement reconstructs the direction's own representative path node (position and cell).
///
/// Returns `Err((node, reason))` at the first inconsistent path node.
pub(crate) fn validate_representative_path(
    positions: &[Position],
    direction: &JumpDirection,
) -> Result<(), (usize, String)> {
    let Some(start) = direction.path.first() else {
        return Ok(());
    };
    let representative = start[3];
    if representative < 0 || representative as usize >= positions.len() {
        return Err((
            0,
            format!("the representative start P{representative} is outside the structure"),
        ));
    }
    for node in 1..direction.path.len() {
        let displacement = direction
            .node_displacements
            .get(node)
            .copied()
            .ok_or_else(|| (node, "direction.node_displacements is absent".to_owned()))?;
        let translated = translated_node(positions, representative as u32, displacement)
            .map_err(|reason| (node, reason))?;
        let encoding = direction.path[node];
        if encoding[3] < 0 || encoding[3] as usize >= positions.len() {
            return Err((
                node,
                format!(
                    "the stored path node position {} is outside the structure",
                    encoding[3]
                ),
            ));
        }
        let expected_cell = [encoding[0], encoding[1], encoding[2]];
        if translated.position != encoding[3] as u32 || translated.cell != expected_cell {
            return Err((
                node,
                format!(
                    "direction.node_displacements[{node}] is inconsistent with path node {node}: translated P{} cell {:?}, expected P{} cell {:?}",
                    translated.position, translated.cell, encoding[3], expected_cell
                ),
            ));
        }
    }
    Ok(())
}

fn fractional_close(fractional: [f64; 3], raw: [f64; 3]) -> bool {
    (0..3).all(|axis| {
        let delta = raw[axis] - fractional[axis];
        (delta - delta.round()).abs() <= FRACTIONAL_TOLERANCE
    })
}

fn all_finite(values: [f64; 3]) -> bool {
    values.iter().all(|value| value.is_finite())
}

#[cfg(test)]
mod tests {
    use mocassin_types::{JumpCollectionId, JumpDirection, Position};

    use super::{TranslatedNode, node_geometry, translated_node, validate_representative_path};

    fn position(index: i32, fractional: Option<[f64; 3]>) -> Position {
        Position {
            vector4: [0, 0, 0, index],
            site_index: 0,
            stable: true,
            allowed_mask: 0b11111,
            fractional,
        }
    }

    fn direction() -> JumpDirection {
        JumpDirection {
            object_id: "translation".to_owned(),
            position_id: 0,
            collection_id: JumpCollectionId::new(0),
            path: vec![[0, 0, 0, 0], [0, 0, 0, 1], [1, 0, 0, 0]],
            movement: vec![[0.0; 3]; 3],
            path_vector: [0.0; 3],
            length: 0.0,
            is_inverse: false,
            node_displacements: vec![[0.0; 3], [0.25, 0.0, 0.0], [1.0, 0.0, 0.0]],
        }
    }

    #[test]
    fn translated_geometry_tracks_cell_offsets_and_wraps() {
        let positions = [
            position(0, Some([0.0, 0.0, 0.0])),
            position(1, Some([0.25, 0.0, 0.0])),
            position(2, Some([0.75, 0.0, 0.0])),
        ];
        assert_eq!(
            translated_node(&positions, 2, [0.25, 0.0, 0.0]).expect("wrap"),
            TranslatedNode {
                position: 0,
                cell: [1, 0, 0],
            }
        );
        assert_eq!(
            node_geometry(&positions, 0, &direction(), 2).expect("same start"),
            Some(TranslatedNode {
                position: 0,
                cell: [1, 0, 0],
            })
        );
    }

    #[test]
    fn representative_validation_rejects_an_inconsistent_cell_or_position() {
        let positions = [
            position(0, Some([0.0, 0.0, 0.0])),
            position(1, Some([0.25, 0.0, 0.0])),
            position(2, Some([0.75, 0.0, 0.0])),
        ];
        let mut bad = direction();
        bad.node_displacements[1] = [0.75, 0.0, 0.0];
        let (node, reason) =
            validate_representative_path(&positions, &bad).expect_err("inconsistent displacement");
        assert_eq!(node, 1);
        assert!(reason.contains("node_displacements"), "{reason}");
    }

    #[test]
    fn a_non_canonical_fractional_coordinate_is_rejected() {
        let positions = [
            position(0, Some([0.0, 0.0, 0.0])),
            position(1, Some([1.25, 0.0, 0.0])),
        ];
        let error = translated_node(&positions, 0, [0.25, 0.0, 0.0])
            .expect_err("non-canonical coordinates must not be matched");
        assert!(error.contains("outside [0, 1)"), "{error}");
    }
}
