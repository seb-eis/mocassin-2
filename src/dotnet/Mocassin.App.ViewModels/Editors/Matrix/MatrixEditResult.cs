// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Matrix;

/// <summary>
/// The outcome of one matrix cell, clipboard, or clear edit.
/// </summary>
/// <param name="IsSuccess">Whether the edit was accepted.</param>
/// <param name="HasChange">Whether the accepted edit changed the model (false for a no-op).</param>
/// <param name="ErrorMessage">The inline error when the edit was refused.</param>
internal readonly record struct MatrixEditResult(bool IsSuccess, bool HasChange, string? ErrorMessage)
{
    /// <summary>Creates an accepted result.</summary>
    /// <param name="hasChange">Whether the model changed.</param>
    /// <returns>The result.</returns>
    public static MatrixEditResult Applied(bool hasChange) => new(true, hasChange, null);

    /// <summary>Creates a refused result.</summary>
    /// <param name="message">The inline error.</param>
    /// <returns>The result.</returns>
    public static MatrixEditResult Rejected(string message) => new(false, false, message);
}
