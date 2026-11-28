// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>Asks for a pairing code.</summary>
/// <param name="EndSession">
/// True when the phone itself asks, after signing in and unlocking with the passphrase: the session ends with the answer,
/// so the phone keeps no unlocked session, only the code to enroll with. The client sets it: it is a courtesy to the
/// phone, not a control, and a client that leaves it out simply keeps its session as any browser would.
/// </param>
public sealed record PairingRequest(bool EndSession);
