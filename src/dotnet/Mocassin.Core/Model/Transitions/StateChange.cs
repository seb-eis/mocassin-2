// SPDX-License-Identifier: MIT

using Mocassin.Core.Ids;

namespace Mocassin.Core.Model.Transitions;

/// <summary>
/// An interchangeable donor/acceptor particle pair at one position of a transition chain.
/// </summary>
/// <param name="Id">The stable state-change identifier.</param>
/// <param name="Name">The user-visible state-change name.</param>
/// <param name="DonorParticleId">The first particle of the interchangeable state-change pair.</param>
/// <param name="AcceptorParticleId">The second particle of the interchangeable state-change pair.</param>
/// <remarks>
/// The pair <c>[D, A]</c> is an interchangeable pair: a stable position may apply <c>D → A</c> or <c>A → D</c>, while
/// the donor/acceptor field order is retained for display and defines the unstable-role convention. The implicit
/// void particle is a valid acceptor, a void donor is allowed only for an explicit reverse vacancy pair, and an
/// unstable-position <c>[D, void]</c> pair stays directional.
/// </remarks>
public sealed record StateChange(
    StateChangeId Id,
    string Name,
    ParticleId DonorParticleId,
    ParticleId AcceptorParticleId);
