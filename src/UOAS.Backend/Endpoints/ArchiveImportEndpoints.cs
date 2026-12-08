using UOAS.Contracts;

namespace UOAS.Backend.Endpoints;

public static class ArchiveImportEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var group = api.MapGroup("/archive-imports");
        group.MapPost("/", (ArchiveImportRequest request, HttpContext http, ArchiveImportStore imports) =>
            imports.Start(request, CollaborationGuard.Session(http)));
        group.MapPut("/{id:guid}/files/{file:int}", async (Guid id, int file, long offset, HttpContext http, ArchiveImportStore imports) =>
        {
            if (!string.Equals(http.Request.ContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Upload a binary chunk.");

            if (http.Request.ContentLength is not (>= 1 and <= ArchiveImport.ChunkBytes))
                throw new ArgumentException("A binary chunk must contain 1 byte to 4 MiB.");

            var chunk = new byte[(int)http.Request.ContentLength.Value];
            await http.Request.Body.ReadExactlyAsync(chunk, http.RequestAborted);
            imports.Append(id, file, offset, chunk, CollaborationGuard.Session(http));
            return Results.NoContent();
        });
        group.MapPost("/{id:guid}/complete", (Guid id, HttpContext http, ArchiveImportStore imports) =>
            imports.Finish(id, CollaborationGuard.Session(http)));
        group.MapDelete("/{id:guid}", (Guid id, HttpContext http, ArchiveImportStore imports) =>
        {
            imports.Cancel(id, CollaborationGuard.Session(http));
            return Results.NoContent();
        });
    }
}
