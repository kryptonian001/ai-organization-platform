using Organization.Application.Security;

namespace Organization.Application.Interfaces.Security;

public interface IToolAuditEvidenceReader
{
    ToolAuditEvidenceSnapshot GetEvidence();
}