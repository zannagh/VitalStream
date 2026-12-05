// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Tests;

public sealed class Vs1SuiteTests
{
    [Fact]
    public void DomainSeparationLabels_AreAllDistinct()
    {
        string[] labels =
        [
            Vs1Suite.SampleLabel,
            Vs1Suite.DataKeyLabel,
            Vs1Suite.PassphraseLabel,
            Vs1Suite.CredentialKeyLabel,
            Vs1Suite.CredentialVerifierLabel,
            Vs1Suite.IdentityRotationLabel,
            Vs1Suite.CommitmentLabel,
            Vs1Suite.WrapLabel,
            Vs1Suite.RootSealLabel,
            Vs1Suite.RecoveryLabel,
            Vs1Suite.DeviceLabel,
            Vs1Suite.ManifestLabel,
            Vs1Suite.FingerprintLabel,
            Vs1Suite.SyncFreshnessLabel,
            Vs1Suite.NoManifestLabel,
            Vs1Suite.BatchLabel,
            Vs1Suite.WriteItemLabel,
        ];

        Assert.Equal(labels.Length, labels.Distinct(StringComparer.Ordinal).Count());
    }
}
