using Kanabol.Application.Abstractions.Messaging;
using Kanabol.Application.Common;

namespace Kanabol.Application.Features.Reports.Queries.GetWorkTimeReport;

/// <summary>
/// GET /api/reports of this kind (SPEC section 5.1.1), for whoever ReportAccess lets read it. The reading is
/// WorkTimeReport's, which the chat's tool reads too.
/// </summary>
public sealed class GetWorkTimeReportQueryHandler(WorkTimeReport report, ReportAccess access)
    : IQueryHandler<GetWorkTimeReportQuery, WorkTimeReportDto>
{
    public async Task<Result<WorkTimeReportDto>> Handle(GetWorkTimeReportQuery query, CancellationToken ct)
    {
        var allowed = await access.Check(query, ct);
        if (allowed.IsFailure)
        {
            return allowed.Error;
        }

        return await report.ReadAsync(query, ct);
    }
}
