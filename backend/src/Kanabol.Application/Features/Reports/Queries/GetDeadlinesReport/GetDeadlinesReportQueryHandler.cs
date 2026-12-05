using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Reports.Queries.GetDeadlinesReport;

/// <summary>
/// GET /api/reports of this kind (SPEC section 5.1.1), for whoever ReportAccess lets read it. The reading is
/// DeadlinesReport's, which the chat's tool reads too.
/// </summary>
public sealed class GetDeadlinesReportQueryHandler(DeadlinesReport report, ReportAccess access)
    : IQueryHandler<GetDeadlinesReportQuery, DeadlinesReportDto>
{
    public async Task<Result<DeadlinesReportDto>> Handle(GetDeadlinesReportQuery query, CancellationToken ct)
    {
        var allowed = await access.Check(query, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        return await report.ReadAsync(query, query.Granularity, ct);
    }
}
