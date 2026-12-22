using System.Data;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DigiByte.Pay.Api.Services;

/// <summary>
/// Gives out the next DGB receive address of an xpub store (specs/045 research R2). The index is taken with one atomic
/// UPDATE ... RETURNING, as <see cref="DdAddressAllocator"/> does, so requests arriving together never share an address.
/// The index is consumed at once: a failed save afterwards leaves a gap, never a reuse.
/// </summary>
public sealed class StoreAddressAllocator(DigiPayDbContext db)
{
    public async Task<(int Index, string Address)> AllocateAsync(PayStore store, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(store.Xpub))
            throw new InvalidOperationException("The store has no xpub.");

        var connection = db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await connection.OpenAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                "UPDATE \"Stores\" SET \"NextAddressIndex\" = \"NextAddressIndex\" + 1 WHERE \"Id\" = @id RETURNING \"NextAddressIndex\" - 1";
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            var id = command.CreateParameter();
            id.ParameterName = "@id";
            id.Value = store.Id;
            command.Parameters.Add(id);
            var index = Convert.ToInt32(await command.ExecuteScalarAsync(ct)
                ?? throw new InvalidOperationException("The store no longer exists."));
            return (index, MerchantAddressService.DeriveAddress(store.Xpub, store.Network, index));
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }
}
