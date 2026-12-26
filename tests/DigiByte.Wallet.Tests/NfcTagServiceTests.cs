using DigiByte.Crypto.Networks;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using NBitcoin;
using static DigiByte.Wallet.Tests.ChangeAddressTests;

namespace DigiByte.Wallet.Tests;

/// <summary>A personal tag's address, unfinished draft and label (specs/047 T022, data-model.md).</summary>
public class NfcTagServiceTests
{
    private static readonly Network Mainnet = DigiByteNetwork.Mainnet;
    private static string Name(string? name) => name is null ? "NFC tag" : $"NFC tag: {name}";

    private sealed record Setup(Env Env, WalletService Wallet, AddressLabelService Labels, NfcTagService Tags)
    {
        public string Id => Wallet.ActiveWallet!.Id;
        public Task<NfcTag> Prepare(decimal? amount = null, string? name = null, bool agreed = false, Network? network = null) =>
            Tags.PrepareAsync(Id, network ?? Mainnet, amount, name, Name, agreed);
        public async Task<string?> Draft() => await Env.Storage.GetAsync(NfcTagService.DraftKey(Id));
    }

    private static Setup With(Env env, WalletService wallet)
    {
        var labels = new AddressLabelService(env.Storage);
        return new(env, wallet, labels, new NfcTagService(env.Storage, wallet, labels));
    }

    private static async Task<Setup> NewAsync()
    {
        var env = new Env();
        var wallet = env.NewService();
        await wallet.CreateWalletAsync("Test", env.Words, Pin);
        await wallet.GetBalanceAsync();
        return With(env, wallet);
    }

    private static async Task<Setup> SingleAddressAsync()
    {
        var env = new Env();
        var wallet = env.NewService();
        await wallet.CreateWalletFromWifAsync("Paper", new Key().GetWif(Mainnet).ToString(), Pin);
        return With(env, wallet);
    }

    [Fact]
    public async Task ANewTag_GetsItsOwnLabelledAddress_AndReceiveDoesNotMove()
    {
        var s = await NewAsync();
        var shown = await s.Wallet.GetReceivingAddressAsync();

        var tag = await s.Prepare(5m, "Tips");

        Assert.NotEqual(shown, tag.Address);
        Assert.Equal(shown, await s.Wallet.GetReceivingAddressAsync());
        Assert.Equal((5m, "Tips"), (tag.AmountDgb, tag.Name));
        var label = (await s.Labels.GetAllAsync(s.Id))[tag.Address];
        Assert.Equal("NFC tag: Tips", label.Label);
        Assert.Equal(AddressLabel.NfcTag, label.Purpose);
    }

    [Fact]
    public async Task TryingAgain_KeepsTheAddress_EvenAfterAReload_WithNewDetails()
    {
        var s = await NewAsync();
        var first = await s.Prepare(5m, "Tips");
        var again = await s.Prepare(7m, "Coffee");
        var reloaded = With(s.Env, await s.Env.ReloadAsync(s.Id));
        var draft = await reloaded.Tags.GetDraftAsync(s.Id, Mainnet);
        var after = await reloaded.Prepare();

        Assert.Equal(first.Address, again.Address);
        Assert.Equal(new NfcTag(first.Address, 7m, "Coffee"), draft);
        Assert.Equal(new NfcTag(first.Address, null, null), after);
        // The name given by default follows the tag's; one the person chose would not.
        Assert.Equal("NFC tag", await reloaded.Labels.GetLabelAsync(s.Id, first.Address));
    }

    [Fact]
    public async Task ANameThePersonGaveTheAddress_IsKept()
    {
        var s = await NewAsync();
        var tag = await s.Prepare(null, "Tips");
        await s.Labels.SetLabelAsync(s.Id, tag.Address, "Market stall");

        await s.Prepare(null, "Coffee");

        Assert.Equal("Market stall", await s.Labels.GetLabelAsync(s.Id, tag.Address));
    }

    [Fact]
    public async Task FinishingATag_EndsTheDraft_AndTheNextTagGetsAnotherAddress()
    {
        var s = await NewAsync();
        var first = await s.Prepare();
        await s.Tags.CompleteAsync(s.Id, first.Address);

        Assert.Null(await s.Draft());
        Assert.Equal(AddressLabel.NfcTag, (await s.Labels.GetAllAsync(s.Id))[first.Address].Purpose);
        Assert.NotEqual(first.Address, (await s.Prepare()).Address);
    }

    [Fact]
    public async Task FinishingAReplacement_LeavesAnotherTagsDraftAlone()
    {
        var s = await NewAsync();
        var old = await s.Prepare();
        await s.Tags.CompleteAsync(s.Id, old.Address);
        var unfinished = await s.Prepare(3m);

        var top = s.Wallet.ActiveWallet!.HandedOutTop;
        var replacement = await s.Tags.ReplaceAsync(s.Id, Mainnet, old.Address, 9m, " New ");
        await s.Tags.CompleteAsync(s.Id, old.Address);

        Assert.Equal(new NfcTag(old.Address, 9m, "New"), replacement);
        Assert.Equal(top, s.Wallet.ActiveWallet.HandedOutTop); // no address used up
        Assert.Equal(unfinished, await s.Tags.GetDraftAsync(s.Id, Mainnet));
    }

    [Fact]
    public async Task OnlyATagsAddress_CanBeWrittenAgain()
    {
        var s = await NewAsync();
        var shown = await s.Wallet.GetReceivingAddressAsync();
        await s.Labels.SetLabelAsync(s.Id, shown, "NFC tag");

        Assert.False(await s.Tags.IsTagAddressAsync(s.Id, shown));
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.Tags.ReplaceAsync(s.Id, Mainnet, shown, null, null));
    }

    [Fact]
    public async Task TheTwentyAddressLimit_PassesThrough_ButAnUnfinishedTagStillWorks()
    {
        var s = await NewAsync();
        var draft = await s.Prepare();
        for (var n = 0; n < 18; n++) await s.Wallet.HandOutRequestAddressAsync();

        Assert.Equal(draft.Address, (await s.Prepare(1m)).Address);
        await s.Tags.CompleteAsync(s.Id, draft.Address);
        var ex = await Assert.ThrowsAsync<ReceiveAddressException>(() => s.Prepare());

        Assert.Equal(ReceiveAddressFailure.TooManyUnusedPastLastUsed, ex.Reason);
        Assert.Null(await s.Draft());
    }

    [Fact]
    public async Task ASingleAddressWallet_GetsNothingBeforeAgreeing()
    {
        var s = await SingleAddressAsync();
        var ex = await Assert.ThrowsAsync<ReceiveAddressException>(() => s.Prepare(1m));

        Assert.Equal(ReceiveAddressFailure.SingleAddress, ex.Reason);
        Assert.Null(await s.Draft());
        Assert.Empty(await s.Labels.GetAllAsync(s.Id));

        await s.Labels.SetLabelAsync(s.Id, await s.Wallet.GetReceivingAddressAsync(), "Paper wallet");
        var tag = await s.Prepare(1m, agreed: true);
        Assert.Equal(await s.Wallet.GetReceivingAddressAsync(), tag.Address);
        var label = (await s.Labels.GetAllAsync(s.Id))[tag.Address];
        Assert.Equal(("Paper wallet", AddressLabel.NfcTag), (label.Label, label.Purpose));

        // Asked each time, also when a draft is waiting.
        await Assert.ThrowsAsync<ReceiveAddressException>(() => s.Prepare(1m));
        await s.Tags.CompleteAsync(s.Id, tag.Address);
        Assert.Equal(tag.Address, (await s.Prepare(agreed: true)).Address);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"Address":"dgbt1qw508d6qejxtdg4y5r3zarvary0c5xw7kq3f7ps"}""")]
    public async Task AnUnreadableOrWrongNetworkDraft_IsDropped(string stored)
    {
        var s = await NewAsync();
        await s.Env.Storage.SetAsync(NfcTagService.DraftKey(s.Id), stored);

        Assert.Null(await s.Tags.GetDraftAsync(s.Id, Mainnet));
        Assert.Equal(s.Env.ReceiveAddress(1), (await s.Prepare()).Address);
    }

    [Fact]
    public async Task DeletingTheWallet_DeletesItsDraftAndAddressNames()
    {
        var s = await NewAsync();
        await s.Prepare();
        await s.Labels.SetLabelAsync("another-wallet", "dgb1qaddr1", "Rent");
        string[] keys = [NfcTagService.DraftKey(s.Id), AddressLabelService.StorageKey(s.Id)];
        foreach (var key in keys) Assert.NotNull(await s.Env.Storage.GetAsync(key));

        await s.Wallet.DeleteWalletAsync(s.Id);

        foreach (var key in keys) Assert.Null(await s.Env.Storage.GetAsync(key));
        Assert.NotNull(await s.Env.Storage.GetAsync(AddressLabelService.StorageKey("another-wallet")));
    }

    [Fact]
    public async Task DetailsThatDoNotFit_AreRefused_BeforeAnAddressIsUsed()
    {
        var s = await NewAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => s.Prepare(0m));
        await Assert.ThrowsAsync<ArgumentException>(() => s.Prepare(null, new string('a', 61)));
        Assert.Null(s.Wallet.ActiveWallet!.HandedOutTop);
        Assert.Null(await s.Draft());
    }
}
