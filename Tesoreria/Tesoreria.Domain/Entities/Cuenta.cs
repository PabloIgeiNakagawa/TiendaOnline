using System.ComponentModel.DataAnnotations;

namespace Tesoreria.Domain.Entities
{
    /// <summary>
    /// Naturaleza contable de la cuenta. Activo y Gasto son deudoras (saldo
    /// natural al Debe); Pasivo, Patrimonio e Ingreso son acreedoras.
    /// </summary>
    public enum TipoCuenta
    {
        [Display(Name = "Activo")]
        Activo = 0,

        [Display(Name = "Pasivo")]
        Pasivo = 1,

        [Display(Name = "Patrimonio")]
        Patrimonio = 2,

        [Display(Name = "Ingreso")]
        Ingreso = 3,

        [Display(Name = "Gasto")]
        Gasto = 4
    }

    /// <summary>
    /// Cuenta del plan contable. El código es el identificador legible y estable:
    /// los asientos se arman por código, no por id, para que el plan sembrado y
    /// la contabilización compartan la misma fuente.
    /// </summary>
    public class Cuenta
    {
        public int CuentaId { get; set; }

        [Required]
        [MaxLength(20)]
        public string Codigo { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string Nombre { get; set; } = string.Empty;

        public TipoCuenta Tipo { get; set; }

        public bool Activa { get; set; } = true;

        public ICollection<LineaAsiento> Lineas { get; set; } = new List<LineaAsiento>();

        /// <summary>El saldo natural de una cuenta deudora crece por el Debe.</summary>
        public bool EsDeudora => Tipo is TipoCuenta.Activo or TipoCuenta.Gasto;
    }
}
