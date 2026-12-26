using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;

namespace Parking.Api.Features.Auth;

public sealed record UserResponse(Guid Id, string Email, string FullName);

public sealed class GetCurrentUserHandler(ParkingDbContext db)
{
    public async Task<Result<UserResponse>> Handle(Guid userId, CancellationToken ct)
    {
        var user = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => new UserResponse(u.Id, u.Email, u.FullName))
            .SingleOrDefaultAsync(ct);

        return user is null
            ? new Error(ErrorType.Unauthorized, "account_not_found", "The account no longer exists.")
            : user;
    }
}
