// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using VitalStream.Authentication.Credentials;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>Only what a bad value throws counts as an unreadable row; a fault of the server stays one.</summary>
public sealed class UnreadableKeyMatchTests
{
    public static TheoryData<Exception, bool> Thrown => new()
    {
        { new InvalidCastException(), true },
        { new OverflowException(), true },
        { new ArgumentOutOfRangeException("synthetic"), true },

        // Text that is not valid UTF-8. A UTF-8 database only takes such bytes from a superuser, so no row is made here.
        { new DecoderFallbackException("synthetic"), true },
        { new InvalidOperationException("synthetic", new InvalidCastException()), true },
        { new InvalidOperationException("synthetic"), false },
        { new ObjectDisposedException("synthetic"), false },
        { new ObjectDisposedException("synthetic", new InvalidCastException()), false },
        { new ArgumentException("synthetic"), false },
        { new ArgumentNullException("synthetic"), false },
        { new TimeoutException(), false },
    };

    [Theory]
    [MemberData(nameof(Thrown))]
    public void OnlyABadValue_MakesARowUnreadable(Exception thrown, bool unreadable) =>
        Assert.Equal(unreadable, ReadableCredentials.IsUnreadable(thrown));
}
