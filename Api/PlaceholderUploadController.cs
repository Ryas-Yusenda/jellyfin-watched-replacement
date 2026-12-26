using System.IO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.WatchedReplacement.Api;

[ApiController]
[Route("Plugins/WatchedReplacement")]
[Authorize(Policy = "RequiresElevation")]
public sealed class PlaceholderUploadController : ControllerBase
{
    private const long MaxUploadSizeBytes = 1024L * 1024 * 1024;
    private const long MaxRequestBodySizeBytes = MaxUploadSizeBytes + 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".3gp",
        ".avi",
        ".divx",
        ".flv",
        ".m2ts",
        ".m4v",
        ".mkv",
        ".mov",
        ".mp4",
        ".mpeg",
        ".mpg",
        ".mts",
        ".ogv",
        ".ts",
        ".vob",
        ".webm",
        ".wmv"
    };

    [HttpPost("Placeholder")]
    [RequestSizeLimit(MaxRequestBodySizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBodySizeBytes)]
    public async Task<IActionResult> UploadPlaceholder([FromForm] IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest("A non-empty video file is required.");
        }

        if (file.Length > MaxUploadSizeBytes)
        {
            return StatusCode(413, "The uploaded video exceeds the 1 GiB limit.");
        }

        var extension = Path.GetExtension(file.FileName);
        if (!AllowedExtensions.Contains(extension))
        {
            return BadRequest("The uploaded file must have a supported video extension.");
        }

        var plugin = Plugin.Instance;
        if (plugin is null)
        {
            return StatusCode(500, "The plugin is not initialized.");
        }

        Directory.CreateDirectory(plugin.DataFolderPath);
        var targetPath = Path.Combine(plugin.DataFolderPath, "placeholder" + extension.ToLowerInvariant());
        var temporaryPath = Path.Combine(plugin.DataFolderPath, $"placeholder-{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var output = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await file.CopyToAsync(output, cancellationToken);
            }

            System.IO.File.Move(temporaryPath, targetPath, true);
            return Content(Path.GetFullPath(targetPath), "text/plain");
        }
        finally
        {
            if (System.IO.File.Exists(temporaryPath))
            {
                System.IO.File.Delete(temporaryPath);
            }
        }
    }
}
