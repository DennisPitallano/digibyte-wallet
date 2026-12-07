using System.Text;
using System.Text.Json;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Storage;
using NBitcoin;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T009: the mint and redeem records persist in the one encrypted DigiDollar blob (spec 016 data-model.md, FR-032).</summary>
public class MintStateStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private sealed class Env
    {
        public TestMemoryStorage Storage { get; } = new();
        public TestAesCrypto Crypto { get; } = new();
        public DigiDollarStore Store { get; }
        public Mnemonic Mnemonic { get; } = new(Wordlist.English, WordCount.Twelve); // generated at run time
        public DigiDollarKeyDerivation Hd { get; }
        public string Secret { get; }

        public Env()
        {
            Store = new DigiDollarStore(Storage, Crypto);
            Hd = new DigiDollarKeyDerivation(Mnemonic, "", "testnet");
            Secret = DigiDollarStore.DeriveStoreSecret(Hd.StorageKeyMaterial());
        }

        /// <summary>The plaintext JSON actually stored, decrypted with the store secret.</summary>
        public async Task<string> StoredJsonAsync(string walletId = "w1")
        {
            var raw = await Storage.GetAsync("dd.state." + walletId);
            var plain = await Crypto.DecryptAsync(Convert.FromBase64String(raw!), Secret);
            return Encoding.UTF8.GetString(plain!);
        }
    }

    private static DigiDollarAccount Account(string walletId = "w1") =>
        new(walletId, DdNetwork.Testnet, 3, 1, true, Now, Now, 2);

    private static MintAttempt Attempt(int n, MintAttemptState state = MintAttemptState.Pending, int ageMinutes = 0) => new()
    {
        Txid = n.ToString("x").PadLeft(64, 'b'),
        RawTxHex = "0200000001",
        OwnerIndex = n,
        OwnerCoinType = 1,
        OwnerKeyHex = n.ToString("x").PadLeft(64, 'c'),
        AmountCents = 10_000,
        Tier = 0,
        CollateralSats = 14_428_571_428_572,
        FeeSats = 10_000_000,
        BuildHeight = 800,
        UnlockHeight = 1140,
        LastMinableHeight = 900,
        SpentCoins = [new DdOutpoint(n.ToString("x").PadLeft(64, 'd'), 1)],
        State = state,
        ExpiredReason = state == MintAttemptState.Expired ? MintExpiredReason.WindowPassed : null,
        CreatedAt = Now.AddMinutes(-ageMinutes),
    };

    private static Vault OpenVault() => new()
    {
        MintTxid = Attempt(1).Txid,
        CollateralVout = 0,
        State = VaultState.Open,
        CollateralSats = 14_428_571_428_572,
        PrincipalCents = 10_000,
        Tier = 0,
        UnlockHeight = 1140,
        BlocksToUnlock = 200,
        MintHeight = 801,
        OwnerKeyHex = Attempt(1).OwnerKeyHex,
        OwnerIndex = 1,
        OwnerCoinType = 1,
        ProgressPercent = 41,
    };

    [Fact]
    public async Task MintRecords_RoundTripThroughTheEncryptedStore()
    {
        var env = new Env();
        var vault = OpenVault();
        var redeem = new PendingRedeem
        {
            Txid = new string('e', 64),
            RawTxHex = "0200000002",
            Vault = vault.Key,
            BurnCents = 10_000,
            ReservedDdInputs = [new DdOutpoint(new string('f', 64), 1)],
            ReservedFeeInputs = [new DdOutpoint(new string('f', 64), 2)],
            BroadcastHeight = 1150,
        };
        var state = new DigiDollarState
        {
            Account = Account(),
            MintAttempts = [Attempt(1, MintAttemptState.Mined), Attempt(2)],
            PendingRedeems = [redeem],
            VaultCache = new VaultCache([vault], 940, Now),
            Reminders = [new UnlockReminder(vault.Key)],
            LabsMintEnabled = true,
        };

        await env.Store.SaveAsync(state, env.Secret);
        var loaded = await env.Store.LoadAsync("w1", env.Secret);

        Assert.NotNull(loaded);
        Assert.True(loaded!.LabsMintEnabled);
        Assert.Equal(2, loaded.MintAttempts.Count);
        Assert.Equal(state.MintAttempts[1].SpentCoins, loaded.MintAttempts[1].SpentCoins);
        Assert.Equal(MintAttemptState.Mined, loaded.MintAttempts[0].State);
        Assert.Equal(900, loaded.MintAttempts[0].LastMinableHeight);
        Assert.Equal(vault, Assert.Single(loaded.VaultCache!.Vaults));
        Assert.Equal(940, loaded.VaultCache.Height);
        var r = Assert.Single(loaded.PendingRedeems);
        Assert.Equal(redeem.ReservedDdInputs, r.ReservedDdInputs);
        Assert.Equal(vault.Key, r.Vault);
        var reminder = Assert.Single(loaded.Reminders);
        Assert.True(reminder.Enabled);
        Assert.Null(reminder.ShownAt);
        Assert.Contains(new DdOutpoint(Attempt(2).SpentCoins[0].Txid, 1), loaded.MintReservedOutpoints());
        Assert.DoesNotContain(Attempt(1).SpentCoins[0], loaded.MintReservedOutpoints()); // mined: released
        Assert.Contains(redeem.ReservedFeeInputs[0], loaded.MintReservedOutpoints());
    }

    [Fact]
    public async Task AStateSavedBeforeSpec016_LoadsWithEmptyMintRecords_AndTheLabsSwitchOff()
    {
        var env = new Env();
        // The JSON shape of a spec 001 state: no mint fields at all.
        var old = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Account = Account(),
            Addresses = Array.Empty<object>(),
            PendingSends = Array.Empty<object>(),
        });
        var cipher = await env.Crypto.EncryptAsync(old, env.Secret);
        await env.Storage.SetAsync("dd.state.w1", Convert.ToBase64String(cipher));

        var loaded = await env.Store.LoadAsync("w1", env.Secret);

        Assert.NotNull(loaded);
        Assert.Empty(loaded!.MintAttempts);
        Assert.Empty(loaded.PendingRedeems);
        Assert.Empty(loaded.Reminders);
        Assert.Null(loaded.VaultCache);
        Assert.False(loaded.LabsMintEnabled);
        Assert.Empty(loaded.MintReservedOutpoints());
    }

    [Fact]
    public async Task AnOwnerAddress_KeepsItsRole_AndAnOldAddressLoadsAsReceive()
    {
        var env = new Env();
        var key = env.Hd.Derive(DigiDollarChain.Receive, 4);
        var state = new DigiDollarState
        {
            Account = Account(),
            Addresses =
            [
                new DigiDollarAddress
                {
                    WalletId = "w1", Address = env.Hd.GetAddress(key), Chain = DigiDollarChain.Receive, Index = 4,
                    Role = DigiDollarAddressRole.Owner, CreatedAt = Now,
                },
            ],
        };

        await env.Store.SaveAsync(state, env.Secret);
        var loaded = await env.Store.LoadAsync("w1", env.Secret);

        Assert.Equal(DigiDollarAddressRole.Owner, loaded!.Addresses[0].Role);
        Assert.Equal(DigiDollarAddressRole.Receive, new DigiDollarAddress
        {
            WalletId = "w1", Address = "x", Chain = DigiDollarChain.Receive, Index = 0, CreatedAt = Now,
        }.Role);
    }

    [Fact]
    public async Task MoreThan200Attempts_KeepsTheNewest200_DroppingTheOldestExpiredFirst_AndNeverAPendingOne()
    {
        var env = new Env();
        var attempts = new List<MintAttempt>();
        // 5 pending (oldest of all), 150 mined, 60 expired: 215 in all, so 15 go, all of them the oldest expired.
        for (var i = 0; i < 5; i++) attempts.Add(Attempt(i, MintAttemptState.Pending, ageMinutes: 10_000 + i));
        for (var i = 5; i < 155; i++) attempts.Add(Attempt(i, MintAttemptState.Mined, ageMinutes: 5_000 + i));
        for (var i = 155; i < 215; i++) attempts.Add(Attempt(i, MintAttemptState.Expired, ageMinutes: i));

        await env.Store.SaveAsync(new DigiDollarState { Account = Account(), MintAttempts = attempts }, env.Secret);
        var loaded = await env.Store.LoadAsync("w1", env.Secret);

        Assert.Equal(DigiDollarState.MaxMintAttempts, loaded!.MintAttempts.Count);
        Assert.Equal(5, loaded.MintAttempts.Count(a => a.State == MintAttemptState.Pending));
        Assert.Equal(150, loaded.MintAttempts.Count(a => a.State == MintAttemptState.Mined));
        var expiredLeft = loaded.MintAttempts.Where(a => a.State == MintAttemptState.Expired).Select(a => a.OwnerIndex).ToList();
        Assert.Equal(45, expiredLeft.Count);
        Assert.Equal(Enumerable.Range(155, 45), expiredLeft.Order()); // the 15 oldest (largest age) went
    }

    [Fact]
    public async Task TheStoredState_HoldsNoPrivateKeySeedOrWif()
    {
        var env = new Env();
        var owner = env.Hd.Derive(DigiDollarChain.Receive, 1);
        var state = new DigiDollarState
        {
            Account = Account(),
            Addresses =
            [
                new DigiDollarAddress
                {
                    WalletId = "w1", Address = env.Hd.GetAddress(owner), Chain = DigiDollarChain.Receive, Index = 1,
                    Role = DigiDollarAddressRole.Owner, CreatedAt = Now,
                },
            ],
            MintAttempts = [Attempt(1)],
            VaultCache = new VaultCache([OpenVault()], 940, Now),
            Reminders = [new UnlockReminder(OpenVault().Key)],
            LabsMintEnabled = true,
        };

        await env.Store.SaveAsync(state, env.Secret);
        var json = await env.StoredJsonAsync();

        var master = ExtKey.CreateFromSeed(env.Mnemonic.DeriveSeed());
        var network = DigiByte.Crypto.Networks.DigiByteNetworkSet.Instance.Testnet;
        var secrets = new List<string>
        {
            master.GetWif(network).ToString(),
            master.Derive(new KeyPath("m/86'/1'/0'")).GetWif(network).ToString(),
            Convert.ToHexString(env.Mnemonic.DeriveSeed()),
        };
        for (var i = 0; i < 5; i++)
        {
            var k = master.Derive(new KeyPath($"m/86'/1'/0'/0/{i}")).PrivateKey;
            secrets.Add(k.GetWif(network).ToString());
            secrets.Add(Convert.ToHexString(k.ToBytes()));
        }
        secrets.AddRange(env.Mnemonic.Words);

        Assert.All(secrets.Take(secrets.Count - 12), s => Assert.DoesNotContain(s, json, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(string.Join(' ', env.Mnemonic.Words), json);
        Assert.DoesNotContain("xprv", json);
        Assert.DoesNotContain("tprv", json);
    }
}
