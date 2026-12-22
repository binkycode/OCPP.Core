namespace OCPP.Core.Management.BackgroundServices.Models
{
    /// <summary>
    /// Home Assistant knows the battery level of the car; an AC charge point usually does not report it.
    /// Without a Url, Token or BatteryEntity the battery level is simply not shown.
    /// </summary>
    public class HomeAssistantSettings
    {
        public string Url { get; set; }

        /// <summary>Long-lived access token (Home Assistant: profile, Security).</summary>
        public string Token { get; set; }

        /// <summary>Sensor with the battery level in percent.</summary>
        public string BatteryEntity { get; set; }
    }
}
