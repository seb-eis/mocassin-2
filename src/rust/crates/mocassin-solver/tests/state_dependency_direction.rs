// SPDX-License-Identifier: MIT

//! The state/solver dependency direction is one-way.

#[test]
fn mocassin_solver_depends_on_mocassin_state() {
    let manifest = include_str!("../Cargo.toml");
    assert!(
        manifest.contains("mocassin-state.workspace = true"),
        "the solver must depend on the internal state crate"
    );
}

#[test]
fn mocassin_state_does_not_depend_on_mocassin_solver() {
    let manifest = include_str!("../../mocassin-state/Cargo.toml");
    assert!(
        !manifest.contains("mocassin-solver"),
        "mocassin-state must not depend on mocassin-solver"
    );
}
