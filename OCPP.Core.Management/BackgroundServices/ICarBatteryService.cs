using System.Threading.Tasks;

namespace OCPP.Core.Management.BackgroundServices
{
    public interface ICarBatteryService
    {
        /// <summary>Battery level of the car in percent, or null when it is not configured or not available.</summary>
        Task<double?> GetStateOfChargeAsync();
    }
}
