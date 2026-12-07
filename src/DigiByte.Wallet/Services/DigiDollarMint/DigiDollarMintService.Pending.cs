using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

// Calls whose user stories are not built yet (spec 016 tasks Phases 4-9). Each moves to its own file with its tests.
public sealed partial class DigiDollarMintService
{


    public Task<RedeemPrepResult> PrepareRedeemAsync(VaultKey vault, CancellationToken ct = default) => throw new NotImplementedException();

    public Task<RedeemResult> RedeemAsync(PreparedRedeem redeem, CancellationToken ct = default) => throw new NotImplementedException();

}
