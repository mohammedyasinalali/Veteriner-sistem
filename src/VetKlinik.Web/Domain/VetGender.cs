using System.ComponentModel.DataAnnotations;

namespace VetKlinik.Web.Domain;

public enum VetGender
{
    [Display(Name = "Kadın")]
    Kadin = 0,

    [Display(Name = "Erkek")]
    Erkek = 1,
}
