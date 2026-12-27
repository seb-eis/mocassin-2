// SPDX-License-Identifier: MIT

using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Dialogs.Requests;

/// <summary>
/// Requests the parameterization template rebase dialog.
/// </summary>
/// <param name="TemplateName">The template name.</param>
/// <param name="OriginalSignature">The template's stored model signature.</param>
/// <param name="TargetSignature">The current compiled model signature.</param>
/// <param name="Diff">The diff to display.</param>
/// <param name="Preview">The pure preview function for one options value.</param>
/// <param name="CanConfirm">Whether applying is allowed (false read-only).</param>
internal sealed record RebaseDialogRequest(
    string TemplateName,
    string OriginalSignature,
    string TargetSignature,
    ParameterizationDiff Diff,
    Func<ParameterizationRebaseOptions, ParameterizationRebaseResult> Preview,
    bool CanConfirm);

/// <summary>
/// The confirmed rebase selection and preview result.
/// </summary>
/// <param name="Options">The selected rebase options.</param>
/// <param name="Preview">The preview result for the selected options.</param>
internal sealed record RebaseDialogResult(
    ParameterizationRebaseOptions Options,
    ParameterizationRebaseResult Preview);
