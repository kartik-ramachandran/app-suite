using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Cosmos.Api.Services;

namespace Cosmos.Api.Controllers;

/// <summary>
/// Folders on this computer read into the knowledge graph. The list itself is
/// kept by Atrium (Settings → Knowledge); this reports progress and starts a
/// read on demand.
/// </summary>
[ApiController]
[Route("api/knowledge/folders")]
[Authorize]
public class KnowledgeFoldersController : ControllerBase
{
    private readonly KnowledgeFolderScanner _scanner;
    public KnowledgeFoldersController(KnowledgeFolderScanner scanner) => _scanner = scanner;

    [HttpGet]
    public IActionResult Status() => Ok(_scanner.Current);

    [HttpPost("scan")]
    public IActionResult Scan()
    {
        _scanner.RequestScan();
        return Accepted(_scanner.Current);
    }
}
