using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterPosters.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BetterPosters.Api;

/// <summary>
/// The settings page's live data: run progress, how many titles have posters, and the preview (admins only).
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("BetterPosters")]
public class StatusController : ControllerBase
{
    private readonly PosterService _posters;

    /// <summary>
    /// Initializes a new instance of the <see cref="StatusController"/> class.
    /// </summary>
    /// <param name="posters">The poster service.</param>
    public StatusController(PosterService posters)
    {
        _posters = posters;
    }

    /// <summary>
    /// How the poster run is going.
    /// </summary>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    public IActionResult Status() => Ok(RunStatus.Snapshot());

    /// <summary>
    /// How many titles have a Lumière poster.
    /// </summary>
    /// <returns>Titles with a poster and titles in total.</returns>
    [HttpGet("Coverage")]
    public IActionResult Coverage()
    {
        var (done, total) = _posters.Coverage();
        return Ok(new { done, total });
    }

    /// <summary>
    /// The kept original posters: how many, and whether putting them back is running.
    /// </summary>
    /// <returns>The state.</returns>
    [HttpGet("Originals")]
    public IActionResult OriginalPosters()
    {
        var (running, done, total) = PosterService.RestoreState;
        return Ok(new { kept = Originals.Count, bytes = Originals.Bytes, restoring = running, done, total, paused = Plugin.Instance?.Configuration.Paused == true });
    }

    /// <summary>
    /// Deletes every kept original without putting any back.
    /// </summary>
    /// <returns>How many files were deleted and the space freed.</returns>
    [HttpDelete("Originals")]
    public IActionResult DeleteOriginals()
    {
        if (PosterService.RestoreState.Running)
        {
            return Conflict("Putting the originals back right now.");
        }

        var (files, bytes) = Originals.DeleteAll();
        return Ok(new { files, bytes });
    }

    /// <summary>
    /// Puts every kept original poster back and pauses Lumière (runs in the background).
    /// </summary>
    /// <returns>Accepted.</returns>
    [HttpPost("Restore")]
    public IActionResult Restore()
    {
        if (PosterService.RestoreState.Running)
        {
            return Conflict("Already putting the originals back.");
        }

        _ = Task.Run(() => _posters.RestoreAsync(CancellationToken.None));
        return Accepted();
    }

    /// <summary>
    /// The badges that can have their own image, and which ones do.
    /// </summary>
    /// <returns>The slots.</returns>
    [HttpGet("Badges")]
    public IActionResult Badges()
    {
        var present = BadgeImages.Present();
        return Ok(BadgeImages.Slots.Select(s => new
        {
            key = s.Key,
            label = s.Label,
            group = s.Group,
            custom = present.Contains(s.Key),
            stamp = BadgeImages.Stamp(s.Key)
        }));
    }

    /// <summary>
    /// A badge's uploaded image.
    /// </summary>
    /// <param name="key">The badge's key.</param>
    /// <returns>The PNG.</returns>
    [HttpGet("Badges/{key}")]
    public IActionResult BadgeImage([FromRoute] string key)
    {
        if (!BadgeImages.IsKnown(key) || !System.IO.File.Exists(BadgeImages.PathOf(key)))
        {
            return NotFound();
        }

        return PhysicalFile(BadgeImages.PathOf(key), "image/png");
    }

    /// <summary>
    /// Uploads an image for a badge (the file as the request body).
    /// </summary>
    /// <param name="key">The badge's key.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Ok, or why not.</returns>
    [HttpPost("Badges/{key}")]
    [RequestSizeLimit(BadgeImages.MaxBytes + 1024)]
    public async Task<IActionResult> UploadBadge([FromRoute] string key, CancellationToken cancellationToken)
    {
        if (!BadgeImages.IsKnown(key))
        {
            return NotFound();
        }

        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        var error = BadgeImages.Save(key, buffer.ToArray());
        return error is null ? Ok() : BadRequest(error);
    }

    /// <summary>
    /// Removes a badge's image (back to the built-in badge).
    /// </summary>
    /// <param name="key">The badge's key.</param>
    /// <returns>Ok.</returns>
    [HttpDelete("Badges/{key}")]
    public IActionResult DeleteBadge([FromRoute] string key)
    {
        if (!BadgeImages.IsKnown(key))
        {
            return NotFound();
        }

        BadgeImages.Delete(key);
        return Ok();
    }

    /// <summary>
    /// A poster for one of the library's movies, made with the settings as they are on the page (not saved).
    /// </summary>
    /// <param name="settings">The settings on the page.</param>
    /// <param name="pick">Which movie (the page's shuffle button counts up).</param>
    /// <param name="itemId">A particular title instead (any movie, show, season or collection).</param>
    /// <param name="poster">With itemId: a TMDb poster to try on it (the poster picker).</param>
    /// <param name="textless">With poster: it has no text on it.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The poster as a JPEG.</returns>
    [HttpPost("Preview")]
    public async Task<IActionResult> Preview([FromBody] PluginConfiguration settings, [FromQuery] int pick, [FromQuery] Guid? itemId, [FromQuery] string? poster, [FromQuery] bool textless, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (itemId is { } id)
        {
            var chosen = _posters.GetItem(id);
            if (chosen is null)
            {
                return NotFound();
            }

            if (poster is not null && !ValidPath(poster))
            {
                return BadRequest();
            }

            var made = await _posters.PreviewAsync(chosen, settings, cancellationToken, poster is null ? null : new Pin(poster, textless)).ConfigureAwait(false);
            return made is null ? NotFound() : File(made, "image/jpeg");
        }

        for (var i = 0; i < 4; i++)
        {
            var item = _posters.PreviewItem(pick + i);
            if (item is null)
            {
                return NotFound();
            }

            var bytes = await _posters.PreviewAsync(item, settings, cancellationToken).ConfigureAwait(false);
            if (bytes is not null)
            {
                Response.Headers["X-Lumiere-Title"] = Uri.EscapeDataString(item.Name ?? string.Empty);
                return File(bytes, "image/jpeg");
            }
        }

        return NotFound();
    }

    /// <summary>
    /// Titles to pick a poster for, by name.
    /// </summary>
    /// <param name="q">What was typed.</param>
    /// <returns>Up to 30 titles.</returns>
    [HttpGet("Picker/Find")]
    public IActionResult FindTitles([FromQuery] string? q)
        => Ok(_posters.Find(q ?? string.Empty).Select(Row));

    /// <summary>
    /// A show's seasons.
    /// </summary>
    /// <param name="id">The show.</param>
    /// <returns>Its seasons.</returns>
    [HttpGet("Picker/{id}/Seasons")]
    public IActionResult Seasons([FromRoute] Guid id)
        => _posters.GetItem(id) is MediaBrowser.Controller.Entities.TV.Series show ? Ok(_posters.SeasonsOf(show).Select(Row)) : NotFound();

    /// <summary>
    /// The titles with a picked poster.
    /// </summary>
    /// <returns>The titles.</returns>
    [HttpGet("Picker/Pinned")]
    public IActionResult Pinned()
        => Ok(Pins.All().Select(_posters.GetItem).OfType<MediaBrowser.Controller.Entities.BaseItem>()
            .OrderBy(PosterService.Label, StringComparer.OrdinalIgnoreCase).Select(Row));

    /// <summary>
    /// Every poster TMDb has for a title, and the one picked (if any).
    /// </summary>
    /// <param name="id">The title.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The title and its posters.</returns>
    [HttpGet("Picker/{id}")]
    public async Task<IActionResult> Posters([FromRoute] Guid id, CancellationToken cancellationToken)
    {
        var item = _posters.GetItem(id);
        if (item is null || !PosterService.Handles(item))
        {
            return NotFound();
        }

        var posters = await _posters.PostersAsync(item, cancellationToken).ConfigureAwait(false);
        var pin = Pins.Get(item.Id);
        return Ok(new
        {
            title = Row(item),
            locked = PosterService.LeaveAlone(item),
            pin = pin is null ? null : new { path = pin.Path, textless = pin.Textless, own = pin.Own is not null },
            posters = posters.Select(p => new { path = p.Path, language = p.Language, width = p.Width, height = p.Height, vote = p.Vote, votes = p.Votes, fromShow = p.FromShow })
        });
    }

    /// <summary>
    /// Picks a poster for a title and puts it on now: a TMDb poster, or (own) the poster it has in Jellyfin.
    /// </summary>
    /// <param name="id">The title.</param>
    /// <param name="request">The pick.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Ok, or why not.</returns>
    [HttpPost("Picker/{id}")]
    public async Task<IActionResult> PinPoster([FromRoute] Guid id, [FromBody] PinRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var item = _posters.GetItem(id);
        if (item is null || !PosterService.Handles(item))
        {
            return NotFound();
        }

        if (!request.Own && (request.Path is null || !ValidPath(request.Path)))
        {
            return BadRequest("Pick a poster.");
        }

        var error = await _posters.PinAsync(item, request.Own ? null : request.Path, request.Textless, cancellationToken).ConfigureAwait(false);
        return error is null ? Ok() : BadRequest(error);
    }

    /// <summary>
    /// Back to the automatic poster for a title.
    /// </summary>
    /// <param name="id">The title.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Ok.</returns>
    [HttpDelete("Picker/{id}")]
    public async Task<IActionResult> Unpin([FromRoute] Guid id, CancellationToken cancellationToken)
    {
        var item = _posters.GetItem(id);
        if (item is null)
        {
            Pins.Remove(id);
            return Ok();
        }

        await _posters.UnpinAsync(item, cancellationToken).ConfigureAwait(false);
        return Ok();
    }

    // a TMDb image path: "/" and letters, digits, "_", "-", "." only
    private static bool ValidPath(string path)
        => path.Length is > 1 and < 80 && path[0] == '/' && path.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') && !path.Contains("..", StringComparison.Ordinal);

    // a title in the picker's lists; tag is its current poster's version, for the thumbnail link
    private static object Row(MediaBrowser.Controller.Entities.BaseItem item) => new
    {
        id = item.Id.ToString("N"),
        label = PosterService.Label(item),
        type = item.GetType().Name,
        pinned = Pins.Get(item.Id) is not null,
        tag = item.HasImage(MediaBrowser.Model.Entities.ImageType.Primary, 0)
            ? item.GetImageInfo(MediaBrowser.Model.Entities.ImageType.Primary, 0)?.DateModified.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : null
    };
}

/// <summary>
/// A poster picked in the picker.
/// </summary>
public sealed class PinRequest
{
    /// <summary>Gets or sets the TMDb path.</summary>
    public string? Path { get; set; }

    /// <summary>Gets or sets a value indicating whether the poster has no text on it.</summary>
    public bool Textless { get; set; }

    /// <summary>Gets or sets a value indicating whether to keep the poster picked in Jellyfin instead.</summary>
    public bool Own { get; set; }
}
