// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;
using VitalStream.Web.Ui;

namespace VitalStream.Web.Tests.Ui;

/// <summary>A new kind of notice needs its own sentence, not the catch-all one.</summary>
public sealed class NoticeTextTests
{
    [Fact]
    public void EveryKind_HasItsOwnSentence()
    {
        var fallback = NoticeText.For("no such kind");
        var sentences = Enum.GetNames<NoticeKind>().Select(NoticeText.For).ToList();

        Assert.DoesNotContain(fallback, sentences);
        Assert.Equal(sentences.Count, sentences.Distinct(StringComparer.Ordinal).Count());
    }
}
