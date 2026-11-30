using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NotaCarioca.Dominio;

namespace NotaCarioca.Testes
{
    [TestClass]
    public class CnpjAlfanumericoTests
    {
        [DataTestMethod]
        [DataRow("12ABC34501DE35")]
        [DataRow("12.ABC.345/01DE-35")]
        [DataRow("12.abc.345/01de-35")]
        [DataRow("04.252.011/0001-10")]
        public void AceitaCnpjComDigitosOficiais(string documento)
        {
            Assert.IsTrue(ValidadorDocumento.ValidarCnpj(documento));
            Assert.IsTrue(ValidadorDocumento.ValidarCpfOuCnpj(documento));
        }

        [DataTestMethod]
        [DataRow("12.ABC.345/01DE-36")]
        [DataRow("12.ABC.345/01DE-3A")]
        [DataRow("12.ÁBC.345/01DE-35")]
        [DataRow("12.ABC_345/01DE-35")]
        [DataRow("12A34567890123")]
        public void RejeitaDigitosOuCaracteresInvalidos(string documento)
        {
            Assert.IsFalse(ValidadorDocumento.ValidarCpfOuCnpj(documento));
        }
    }
}
