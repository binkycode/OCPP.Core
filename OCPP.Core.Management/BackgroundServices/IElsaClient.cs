using System;
using System.Threading.Tasks;

namespace OCPP.Core.Management.BackgroundServices
{
    public interface IElsaClient
    {
        bool IsConfigured { get; }

        /// <summary>
        /// Sends the Excel report to Elsa, which stores it as a PDF: an open purchase invoice without VAT.
        /// Sending the same title again does not create a second invoice.
        /// </summary>
        Task<ElsaImportResult> ImportInvoiceAsync(byte[] excel, string title, DateOnly date, decimal amount);
    }

    /// <param name="Created">false: Elsa already had a document with this title.</param>
    /// <param name="Archived">false: Elsa could not find the contact or document type; the document is in the inbox.</param>
    public record ElsaImportResult(int Id, bool Created, bool Archived);
}
