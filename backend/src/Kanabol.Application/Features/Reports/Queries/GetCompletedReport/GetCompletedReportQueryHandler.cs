using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Reports.Queries.GetCompletedReport;

/// <summary>
/// The tasks finished in the interval (SPEC section 5.1.1), for whoever ReportAccess lets read them. The
/// counting is CompletedReport's, which the chat's tool reads too.
/// </summary>
public sealed class GetCompletedReportQueryHandler(CompletedReport report, ReportAccess access)
    : IQueryHandler<GetCompletedReportQuery, CompletedReportDto>
{
    public async Task<Result<CompletedReportDto>> Handle(GetCompletedReportQuery query, CancellationToken ct)
    {
        var allowed = await access.Check(query, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        return await report.ReadAsync(query, query.Granularity, ct);
    }
}
