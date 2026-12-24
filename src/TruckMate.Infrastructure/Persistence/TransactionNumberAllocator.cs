using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Domain.Entities;

namespace TruckMate.Infrastructure.Persistence;

public sealed class TransactionNumberAllocator : ITransactionNumberAllocator
{
    private readonly TruckMateDbContext _context;
    private readonly IDateTimeProvider _dateTimeProvider;

    public TransactionNumberAllocator(TruckMateDbContext context, IDateTimeProvider dateTimeProvider)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _dateTimeProvider = dateTimeProvider ?? throw new ArgumentNullException(nameof(dateTimeProvider));
    }

    public async Task<string> AllocateAsync(CancellationToken cancellationToken = default)
    {
        var year = _dateTimeProvider.Now.Year;
        var shortYear = year % 100;

        var strategy = _context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            // Default (READ COMMITTED) transaction: the counter row is already protected by the UPDLOCK + HOLDLOCK hint below, which
            // locks the row (or the key range when the year has no row yet) until commit. Do NOT use IsolationLevel.Serializable
            // here: with the pooled connection (MultipleActiveResultSets=True) the Serializable level leaked into later,
            // unrelated operations on the same connection (stress QA: 65 % of fresh read scopes ran SERIALIZABLE), which made
            // Reprint/report reads take range locks and deadlock with First/Second Weight inserts.
            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            var counter = _context.Database.IsSqlServer()
                ? await _context.TransactionCounters
                    .FromSqlInterpolated($"""
                        SELECT *
                        FROM [TransactionCounters] WITH (UPDLOCK, HOLDLOCK)
                        WHERE [YearValue] = {year}
                        """)
                    .SingleOrDefaultAsync(cancellationToken)
                : await _context.TransactionCounters
                    .SingleOrDefaultAsync(x => x.YearValue == year, cancellationToken);

            if (counter is null)
            {
                counter = new TransactionCounter(year, 1);
                await _context.TransactionCounters.AddAsync(counter, cancellationToken);
            }
            else
            {
                counter.LastSequence += 1;
            }

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return $"{shortYear:D2}-{counter.LastSequence:D5}";
        });
    }
}




//using Microsoft.EntityFrameworkCore;
//using TruckMate.Application.Abstractions.Persistence;
//using TruckMate.Domain.Entities;

//namespace TruckMate.Infrastructure.Persistence;

//public sealed class TransactionNumberAllocator : ITransactionNumberAllocator
//{
//    private readonly TruckMateDbContext _context;

//    public TransactionNumberAllocator(TruckMateDbContext context)
//    {
//        _context = context;
//    }

//    public async Task<string> AllocateAsync(CancellationToken cancellationToken = default)
//    {
//        var year = DateTime.Now.Year;
//        var shortYear = year % 100;

//        await using var transaction = await _context.Database.BeginTransactionAsync(
//            global::System.Data.IsolationLevel.Serializable,
//            cancellationToken);

//        var counter = _context.Database.IsSqlServer()
//            ? await _context.TransactionCounters
//                .FromSqlInterpolated($"""
//                    SELECT *
//                    FROM [TransactionCounters] WITH (UPDLOCK, HOLDLOCK)
//                    WHERE [YearValue] = {year}
//                    """)
//                .SingleOrDefaultAsync(cancellationToken)
//            : await _context.TransactionCounters
//                .SingleOrDefaultAsync(x => x.YearValue == year, cancellationToken);

//        if (counter is null)
//        {
//            counter = new TransactionCounter(year, 1);
//            await _context.TransactionCounters.AddAsync(counter, cancellationToken);
//        }
//        else
//        {
//            counter.LastSequence += 1;
//        }

//        await _context.SaveChangesAsync(cancellationToken);
//        await transaction.CommitAsync(cancellationToken);

//        return $"{shortYear:D2}-{counter.LastSequence:D5}";
//    }
//}
