using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using NBitcoin;
using static DigiByte.Crypto.Tests.DigiDollar.BuilderTestKit;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Spec 015 T027: what the builders make, the reader reads back as the request (US3 acceptance 5).</summary>
public class BuildReadRoundTripTests
{
    [Fact]
    public void RandomMintsAndRedeems_ReadBackToTheirRequests()
    {
        var rng = new Random(15_015); // seeded: the same cases every run
        for (var n = 0; n < 40; n++)
        {
            var cents = rng.NextInt64(10_000, 10_000_001);
            var tier = rng.Next(0, 10);
            var height = rng.Next(1, 30_000_000);
            var collateral = rng.NextInt64(1_000, 5_000_000_000);
            var req = Mint(out var owner, out _, cents, tier, height, collateral, funding: collateral + rng.NextInt64(10_000_000, 900_000_000));
            var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req with { Quote = req.Quote with { MinimumSats = collateral } }));

            var facts = Assert.IsType<ReadResult.Mint>(VaultReader.Read(built.Unsigned, Reg)).Facts;
            Assert.Equal(cents, facts.PrincipalCents);
            Assert.Equal(tier, facts.Tier);
            Assert.Equal(DigiDollarConsensus.UnlockHeight(height, DigiDollarConsensus.TierByIndex(tier)!), facts.UnlockHeight);
            Assert.Equal(collateral, facts.CollateralSats);
            Assert.Equal(Convert.ToHexStringLower(req.OwnerKey), facts.OwnerKeyHex);
            Assert.Equal(0u, facts.CollateralOutpoint.N);

            var health = rng.Next(1, 200);
            var burn = EmergencyBurnCalculator.Required(cents, health);
            var extra = rng.Next(2) == 0 ? 0 : rng.NextInt64(100, 50_000);
            var redeemReq = Redeem(facts, out _, out _, ddCents: [burn + extra], health: health);
            var redeem = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(redeemReq));
            var ddIn = redeemReq.DdInputs.ToDictionary(d => d.Outpoint, d => d.AmountCents);

            var r = Assert.IsType<ReadResult.Redeem>(VaultReader.Read(redeem.Unsigned, Reg, o => ddIn.TryGetValue(o, out var c) ? c : null)).Facts;
            Assert.Equal(facts.CollateralOutpoint, r.ClosedOutpoint);
            Assert.Equal(extra, r.DdChangeCents);
            Assert.Equal(burn, r.DdBurnedCents);
            Assert.Equal(collateral, r.CollateralReturnSats);
            Assert.Equal((uint)facts.UnlockHeight, r.LockTime);
        }
    }
}
