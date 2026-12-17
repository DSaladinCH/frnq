using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace DSaladin.Frnq.Api.Quote;

[Table("quote_price")]
public class QuotePrice
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; } // Optional: add PK for quote_price if needed
	public int QuoteId { get; set; } // FK to QuoteModel
	public DateTime Date { get; set; }
	public decimal Open { get; set; }
	public decimal Close { get; set; }
	public decimal Low { get; set; }
	public decimal High { get; set; }
	public decimal? AdjustedClose { get; set; }

	/// <summary>
	/// The number of new shares per old share if a stock split took effect on this day (10 for a 10:1 split), otherwise null.
	/// </summary>
	[JsonIgnore]
	public decimal? SplitRatio { get; set; }

	[NotMapped]
	[JsonIgnore]
	public string Currency { get; set; } = string.Empty;

	[JsonIgnore]
	public virtual QuoteModel Quote { get; set; } = null!;
}