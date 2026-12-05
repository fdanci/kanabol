using Kanabol.Domain.Common;

namespace Kanabol.Application.Features.Search;

/// <summary>
/// The vectorization for the search by meaning (SPEC section 19.4): off unless Embeddings:Enabled is true, and
/// then checked at start, so a machine without the model's keys still starts. Embeddings__Enabled=true and the
/// rest come from .env in compose; the Azure ones are in Embeddings:Azure. A message names the setting, never
/// its value, so a key can't end up in a log.
/// </summary>
public sealed class EmbeddingsOptions
{
    public const string SectionName = "Embeddings";

    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(1);

    /// <summary>A longer interval would leave a new task out of the search for days.</summary>
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromDays(1);

    public const int MaximumBatchSize = 2048;

    /// <summary>A thousand chunks of FileChunks.Size are about 150 pages.</summary>
    public const int MaximumFileChunks = 1000;

    public bool Enabled { get; set; }

    /// <summary>
    /// Whether the files' text goes into the search too (SPEC section 26.4), off unless set, and only with Enabled:
    /// off, no file is read, no file's chunk is made again and the search takes none of those it has.
    /// </summary>
    public bool FilesEnabled { get; set; }

    /// <summary>
    /// The most chunks of one file that go into the search, from its start: 100 are about 15 pages. A longer file
    /// is cut, and the log says so.
    /// </summary>
    public int MaxFileChunks { get; set; } = 100;

    /// <summary>How often the worker looks for tasks to vectorize.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>The texts sent to the model in one call. Azure takes at most 2048.</summary>
    public int BatchSize { get; set; } = 64;

    /// <summary>
    /// The name of the model the deployment runs, such as text-embedding-3-small, written next to each vector.
    /// No default: a wrong name would mix vectors of two models under one.
    /// </summary>
    public string Model { get; set; } = "";

    /// <summary>
    /// What a million tokens cost, in dollars, from the provider's price page (SPEC section 23.3): 0.025 for
    /// text-embedding-3-small. Azure gives it for a thousand tokens, 0.000025. No default: it changes with
    /// Embeddings:Model.
    /// </summary>
    public decimal? UsdPerMillionTokens { get; set; }

    /// <summary>
    /// What one call costs at today's price, in dollars. Read only with the vectorization on, when the price was
    /// checked at start.
    /// </summary>
    public decimal CostOf(int tokens) => TokenPrice.Cost(tokens, UsdPerMillionTokens!.Value);
}
