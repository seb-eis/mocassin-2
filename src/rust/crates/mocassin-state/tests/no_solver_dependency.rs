// SPDX-License-Identifier: MIT

//! The neutral state crate must never depend on the solver.

#[test]
fn the_state_manifest_never_depends_on_the_solver() {
    let manifest = include_str!("../Cargo.toml");
    assert!(
        !manifest.contains("mocassin-solver"),
        "mocassin-state must not depend on mocassin-solver"
    );
}
