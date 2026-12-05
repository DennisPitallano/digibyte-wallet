using DigiByte.Crypto.Addresses;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Crypto.Tests;

/// <summary>
/// T002 (specs/001): vectors captured from a real DigiByte Core v9.26.7 node on 2026-12-05, not computed by this code.
///
/// Keys: the master key of the "abandon … about" test mnemonic was imported into blank descriptor wallets as
/// <c>tr(tprv/86h/{coin}h/0h/{0,1}/*)</c>, and the addresses came from Core's own <c>getdigidollaraddress</c> (the path
/// DigiDollar's <c>GetHDKeyForDigiDollar</c> takes) and <c>deriveaddresses</c>. The node ran regtest, which derives exactly as
/// the other networks do; only the address prefix differs, so the output keys are network-independent.
///
/// Coin types: Core's descriptor wallet uses <c>86h/0h</c> on mainnet and <c>86h/1h</c> on test chains
/// (<c>src/wallet/scriptpubkeyman.cpp</c>, upstream <c>develop</c>). This wallet uses <c>86'/20'</c> on mainnet, so a Core
/// mainnet wallet and this wallet hold DD at different keys for the same seed; restore also scans <c>86'/0'</c>.
/// </summary>
public class DigiDollarCoreVectorsTests
{
    private const string Mnemonic =
        "abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about";

    private static readonly ExtKey Master = new Mnemonic(Mnemonic, Wordlist.English).DeriveExtKey();

    public static TheoryData<int, DigiDollarChain, int, string> CoreOutputKeys => new()
    {
        // m/86'/0'/0' — Core's mainnet path (also the official BIP86 test vectors)
        { 0, DigiDollarChain.Receive, 0, "a60869f0dbcf1dc659c9cecbaf8050135ea9e8cdc487053f1dc6880949dc684c" },
        { 0, DigiDollarChain.Receive, 1, "a82f29944d65b86ae6b5e5cc75e294ead6c59391a1edc5e016e3498c67fc7bbb" },
        { 0, DigiDollarChain.Change, 0, "882d74e5d0572d5a816cef0041a96b6c1de832f6f9676d9605c44d5e9a97d3dc" },
        // m/86'/1'/0' — Core's testnet26 / regtest path, and this wallet's testnet path
        { 1, DigiDollarChain.Receive, 1, "2befa14431d4cb71889ea1df7a7eaa2f1d8b9107e60b01564e15dabe5c0dfd32" },
        { 1, DigiDollarChain.Change, 0, "d73acf6667b7850e6e00e21bb4525a2c5e2d88956a3d2c35b0bc06f4b0df01bc" },
        { 1, DigiDollarChain.Change, 1, "75e65f883de5872731d98ea86f5f0862f09239d0e9b00f49f592069c184d02a2" },
        // m/86'/20'/0' — this wallet's mainnet path, imported into Core as a descriptor
        { 20, DigiDollarChain.Receive, 0, "c658b546f759d43b3472685c282f6024ab34109550cb8e7a23fd665bd19cd5d1" },
        { 20, DigiDollarChain.Receive, 1, "1d06e2bb670bee35f80a46a719e395b2a4522b6b7661ea83d62477f1cffb6d64" },
        { 20, DigiDollarChain.Change, 0, "cb45850388c6969d053fe5d839004acbf81ee056ecdccce0a89553faf0aee609" },
    };

    [Theory]
    [MemberData(nameof(CoreOutputKeys))]
    public void Derivation_Matches_DigiByteCore(int coinType, DigiDollarChain chain, int index, string expectedOutputKey)
    {
        var hd = new DigiDollarKeyDerivation(Master, coinType == 1 ? "testnet" : "mainnet", coinType);
        var key = hd.Derive(chain, index);
        Assert.Equal(expectedOutputKey, Convert.ToHexString(key.OutputKey.ToBytes()).ToLowerInvariant());
    }

    [Theory]
    [InlineData("RD2qQKo1yH7sMhrsvY9eLXkeaBvU8fHfiwk5pWTjQL6bnNXrDuc7", "a60869f0dbcf1dc659c9cecbaf8050135ea9e8cdc487053f1dc6880949dc684c")]
    [InlineData("RD1udXSXv1E1GSwiuuHWnVVGHt6QTsWSoviwXVQQUFmqXGWPSsjm", "2befa14431d4cb71889ea1df7a7eaa2f1d8b9107e60b01564e15dabe5c0dfd32")]
    [InlineData("RD35djWFKmvZ5ZJscC4xyifd7fpabs62t9WYh9Atb6LXigoEtSWE", "c658b546f759d43b3472685c282f6024ab34109550cb8e7a23fd665bd19cd5d1")]
    public void Address_Encoding_Matches_CoresGetDigiDollarAddress(string coreAddress, string outputKey)
    {
        Assert.Equal(coreAddress, DigiDollarAddressValidator.Encode(Convert.FromHexString(outputKey), "regtest"));
    }

    [Fact]
    public void Defaults_AreThisWalletsPaths()
    {
        var mainnet = new DigiDollarKeyDerivation(Master, "mainnet").Derive(DigiDollarChain.Receive, 0);
        var testnet = new DigiDollarKeyDerivation(Master, "testnet").Derive(DigiDollarChain.Receive, 0);
        Assert.Equal("m/86'/20'/0'/0/0", mainnet.Path);
        Assert.Equal("m/86'/1'/0'/0/0", testnet.Path);
    }

    /// <summary>
    /// A transfer built and signed by <see cref="DigiDollarTransferBuilder"/> (spending a DD output the node wallet sent
    /// to <c>m/86'/1'/0'/0/0</c>) that the v9.26.7 node accepted with <c>testmempoolaccept</c>, relayed and mined
    /// (<see cref="DigiDollarRegtestAcceptanceTests"/>). Pins the shape a real node took.
    /// </summary>
    [Fact]
    public void NodeAcceptedTransfer_HasTheExpectedShape()
    {
        const string hex =
            "700700020001022352986eab7c9bc693d532a9efa5f4b210c33a7096847108018987e31c7500140000000000ffffffffd46645a1c63f17d9" +
            "f7a731bc90e4b21bd32dca132fd3fa85af39dfb30b8885840000000000ffffffff040000000000000000225120faffddd8b4891b82328286" +
            "c4a897b53045b2b9f59721b15c2728dd9a91c7b4630000000000000000225120d73acf6667b7850e6e00e21bb4525a2c5e2d88956a3d2c35" +
            "b0bc06f4b0df01bc804a5d05000000001600143dc21d94671788db3f2e5f1bd606dea486bfb5f600000000000000000c6a0244440102022c" +
            "0102c80001401907c53331d27b22cf85969604ba3af81b5ba1fa98995549eec3ac3848e77c7737ca2f25f364912cc207c3b6d2add99026f5" +
            "21c3f23db07acd6f4d30b730172a024730440220279ceb25f99f0b0dc5c90dad44ec102c87eb77acbaad074ab13075ff5846de7e02207733" +
            "4e5ee608073204a2dcaed97b4db304a6ea0c5e210b19f57ed539f73a2952012103914d0e3ffa2a2248d04f0f1fffd617f86b284bfe70ef01" +
            "e12371eff3e310855c00000000";

        var tx = Transaction.Parse(hex, DigiByteNetwork.Regtest);
        Assert.Equal("68a87d179aacf09f86c16f54cad6bde6900cdb777cda2386101bbd41ee45b22f", tx.GetHash().ToString());
        Assert.Equal(0x02000770u, tx.Version);

        // DD input: one 64-byte Schnorr signature, so SIGHASH_DEFAULT (no sighash byte) is what the node accepts.
        Assert.Equal(1, tx.Inputs[0].WitScript.PushCount);
        Assert.Equal(64, tx.Inputs[0].WitScript[0].Length);

        // Outputs: $3.00 to the node wallet, $2.00 change to m/86'/1'/0'/1/0, DGB change, then the OP_RETURN.
        Assert.Equal(Money.Zero, tx.Outputs[0].Value);
        Assert.Equal(Money.Zero, tx.Outputs[1].Value);
        Assert.True(DigiDollarScripts.TryGetOutputKey(tx.Outputs[1].ScriptPubKey, out var changeKey));
        Assert.Equal("d73acf6667b7850e6e00e21bb4525a2c5e2d88956a3d2c35b0bc06f4b0df01bc", Convert.ToHexString(changeKey).ToLowerInvariant());
        Assert.True(DigiDollarScripts.TryParseOpReturn(tx.Outputs[3].ScriptPubKey, out var type, out var amounts));
        Assert.Equal(DigiDollarTxType.Transfer, type);
        Assert.Equal([300L, 200L], amounts);
    }
}
