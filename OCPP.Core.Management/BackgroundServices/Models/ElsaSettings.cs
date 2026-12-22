namespace OCPP.Core.Management.BackgroundServices.Models
{
    /// <summary>
    /// Elsa (document archive on the same Pi). Without a Url or Key the quarterly report is only mailed.
    /// </summary>
    public class ElsaSettings
    {
        public string Url { get; set; }

        /// <summary>The same value as Integrations:Ocpp:Key in Elsa.</summary>
        public string Key { get; set; }

        /// <summary>Existing contact in the Elsa workspace, as "first name last name".</summary>
        public string Contact { get; set; }
    }
}
