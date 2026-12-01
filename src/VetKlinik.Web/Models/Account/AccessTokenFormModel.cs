using System.ComponentModel.DataAnnotations;

namespace VetKlinik.Web.Models.Account;

/// <summary>Yeni MCP anahtarı: kullanıcının tanıyacağı bir ad ve geçerlilik süresi.</summary>
public class AccessTokenFormModel
{
    [Display(Name = "Ad")]
    [Required(ErrorMessage = "Ad zorunludur (ör. \"Claude Desktop\").")]
    [StringLength(100, ErrorMessage = "Ad en fazla 100 karakter olabilir.")]
    public string Name { get; set; } = "";

    [Display(Name = "Geçerlilik")]
    public int ValidityDays { get; set; } = 90;
}
