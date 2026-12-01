using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Reports.Queries.GetCycleTimeReport;

/// <summary>
/// GET /api/reports of this kind (SPEC section 5.1.1), for whoever ReportAccess lets read it. The reading is
/// CycleTimeReport's, which the chat's tool reads too.
/// </summary>
public sealed class GetCycleTimeReportQueryHandler(CycleTimeReport report, ReportAccess access)
    : IQueryHandler<GetCycleTimeReportQuery, CycleTimeReportDto>
{
    public async Task<Result<CycleTimeReportDto>> Handle(GetCycleTimeReportQuery query, CancellationToken ct)
    {
        var allowed = await access.Check(query, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        return await report.ReadAsync(query, ct);
    }
}
