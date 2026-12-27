# Author the ceria model in the GUI

This tutorial authors the particle and structure half of the ceria sample entirely in the desktop editors. The
transitions and the transition editor are covered by
[Author the ceria KMC migration in the GUI](ceria-kmc.md).

The reference project is `samples/ceria/ceria.mocprj`; the empty starting point is `samples/blank/blank.mocprj`.

## 1. Particles and sets

Open **Model → Particles**.

1. Add `Ce4+` with symbol `Ce`, charge `+4`, not a vacancy.
2. Add `O2-` with symbol `O`, charge `-2`, not a vacancy.
3. Add `Vacancy` with symbol `Vc`, charge `0`, vacancy enabled.
4. Add the sets in **Model → Particle sets**:
   - `Cerium site`: `Ce4+`.
   - `Oxygen site`: `O2-`, `Vacancy` (first member is the default occupation).
   - `Oxygen transition site`: `Vacancy`, `O2-`.

Use the set detail's **Project particles** list with drag or the **Add** button; the first member shows the
default-occupation badge. A referenced particle cannot be deleted until its set or transition dependency is
removed.

## 2. Space group and cell

Open **Model → Structure**.

1. Search `225`, select the cubic setting, and inspect the operation list and the candidate orbit preview.
   Apply the setting.
2. In **Cell parameters**, set `a = 5.41`; the cubic locks set `b = c = 5.41` and all angles to `90°`. Apply.
3. Confirm the live vectors and volume and the summary's reference-site count, volume, and density.

## 3. Sites and the P1 preview

Open **Model → Sites** and add:

| Name | Fractional | Stability | Particle set |
| --- | --- | --- | --- |
| `Ce` | `0, 0, 0` | stable | `Cerium site` |
| `O` | `0.25, 0.25, 0.25` | stable | `Oxygen site` |
| `O transition` | `0.5, 0.25, 0.25` | unstable | `Oxygen transition site` |

Select `O` and open the P1 preview. The orbit rows show the fractional and Cartesian positions, the canonical
`P` index, and the orbit-member index; the whole-structure list is in `P` order. The plane selector projects the
positions onto a–b, a–c, or b–c. No generating-operation label is shown.

If an edit would overlap another site, the form shows `STR007` and disables Apply; correct the position or the
particle set before applying.

## 4. Dummies and summary

- Open **Model → Dummy positions** to add visual-only markers. They use the **◇** glyph and are excluded from
  simulation compilation.
- The structure summary derives every value from the structure value and preview: reference sites, P1
  positions, stable/unstable positions (labelled positions), volume, reference-site density in Å⁻³, the orbit
  table, and the `STR009` large-P1 warning. It does not run the on-demand statistics service.

## 5. Save and validate

Save the project and run:

```bash
mocassin validate samples/ceria/ceria.mocprj
```

The particle, structure, and site diagnostics should be clean. This project has no transitions and no simulations,
so there are no transition or simulation diagnostics to fix; add them in [the KMC tutorial](ceria-kmc.md).

## 6. Energy environments and clusters (25A1/25A2)

Open **Energy → Stable environment** from the explorer. The ceria sample loads a `2.7 Å` cutoff. Change it only
when the sampling range should change; the live totals update after the short debounce and the advisory cost panel
reports the shared pair/cluster estimates. Add filters from the filter card if a specific site pair must be
excluded; the radial shell marks the points the selected filter would remove.

Open **Energy → Unstable environments**. The `O transition` site is `Custom` with its `1.5 Å` cutoff. The detail
shows the sampled unstable–stable pair count. **Inherit stable cutoff** removes the authored environment; a
cluster centred on the site then needs a custom environment (`ENM007`), so fix or remove that cluster first.
**Copy from** another custom site is available when more than one unstable environment exists.

Apply commits one undo entry. Open **Energy → Clusters** to see the ceria `Oxygen migration edge` cluster. The
detail shows its two offsets, resolved distances, mini preview, and raw/unique permutation counts; edit or add a
cluster only when its centre/offsets pass the Core and geometry gates. The cluster document also offers the
explicit **Compile preview** panel, which validates and compiles the sample and shows the compiled counts.
Open **Parameterizations → Parameterization templates**. The project already has the `Ceria parameters` template;
select its row, click **Compile model** in the detail toolbar, and open the **Site energies** section to inspect or
author its sparse site energies in the hosted matrix. The template has `O`/`O2-` at `-0.5 eV` and a stored zero
`Vacancy` entry; the matrix shows the O row with `O2- = -0.5`, the O transition row, and the used-particle columns
`Ce4+`, `O2-`, and `Vacancy`. Explicit entries (including the stored zero) show a leading `•` marker and a
`, template-edited` accessible suffix; the site table shows explicit and non-zero counts. To reauthor the array,
clear the O row, set the `O`/`O2-` cell to `-0.5`, and use **Export CSV** / **Import CSV** for a full snapshot.
Row/column zero, rectangular paste, clear, and a CSV import are each one undo entry. A non-zero value on the
unstable `O transition` site is shown as an unstable-site barrier offset; the value is the template's offset, not a
computed total barrier. There is no model site-energy background or reset-to-model action. If the invalid card
appears, repair it with its explicit remove-all action when Core permits (a template referenced by a build template
remains blocked and names the build template); structural project errors disable value edits while Delete is the
recovery action. The same workspace also hosts the pair, group, transition-rule-frequency, completeness/quality,
rebase, and JSON fragment exchange surfaces described in the parameterization user guide.
