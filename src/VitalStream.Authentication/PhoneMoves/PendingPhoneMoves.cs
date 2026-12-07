// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// The moves to phone keys under way, one per account, in memory: a restart ends them, and the owner starts again. The
/// move code is 128 random bits, used once, for <see cref="CodeLifetime"/>; the move ends after <see cref="MoveLifetime"/>
/// or <see cref="MaxWrongCodes"/> wrong codes.
/// </summary>
public sealed class PendingPhoneMoves(TimeProvider time)
{
    public const int CodeSize = 16;

    public const int MaxWrongCodes = 5;

    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan MoveLifetime = TimeSpan.FromHours(1);

    private readonly Lock gate = new();

    private readonly Dictionary<Guid, PendingPhoneMove> moves = [];

    /// <summary>Starts a move, replacing the account's earlier one; returns it with its code, shown once.</summary>
    public (PendingPhoneMove Move, byte[] Code) Start(Guid userId, Guid sessionId, Guid moveId, long oldCounter, byte[] oldHash)
    {
        var code = RandomNumberGenerator.GetBytes(CodeSize);
        var now = time.GetUtcNow();
        var move = new PendingPhoneMove
        {
            MoveId = moveId, UserId = userId, SessionId = sessionId, CodeHash = SHA256.HashData(code), OldCounter = oldCounter,
            OldHash = oldHash, CodeExpiresAt = now + CodeLifetime, Until = now + MoveLifetime,
        };
        lock (gate)
        {
            moves[userId] = move;
        }

        return (move, code);
    }

    /// <summary>The account's move under way; null when none, or when it ended.</summary>
    public PendingPhoneMove? Find(Guid userId, Guid? moveId = null)
    {
        lock (gate)
        {
            if (!moves.TryGetValue(userId, out var move) || time.GetUtcNow() > move.Until || move.WrongCodes >= MaxWrongCodes)
            {
                moves.Remove(userId);
                return null;
            }

            return moveId is null || move.MoveId == moveId ? move : null;
        }
    }

    /// <summary>
    /// Uses the move code for <paramref name="deviceId"/>: once, before it expires. A wrong code counts; the move ends at
    /// <see cref="MaxWrongCodes"/>. True when the code was right and is now used up.
    /// </summary>
    public bool UseCode(PendingPhoneMove move, ReadOnlySpan<byte> code, Guid deviceId)
    {
        ArgumentNullException.ThrowIfNull(move);
        lock (gate)
        {
            var right = code.Length == CodeSize && CryptographicOperations.FixedTimeEquals(SHA256.HashData(code), move.CodeHash);
            if (!right || move.HandedOffTo is not null || time.GetUtcNow() > move.CodeExpiresAt)
            {
                move.WrongCodes++;
                return false;
            }

            move.HandedOffTo = deviceId;
            return true;
        }
    }

    /// <summary>Ends the move, if it is still the account's.</summary>
    public void Remove(Guid userId, Guid moveId)
    {
        lock (gate)
        {
            if (moves.TryGetValue(userId, out var move) && move.MoveId == moveId)
            {
                moves.Remove(userId);
            }
        }
    }
}
