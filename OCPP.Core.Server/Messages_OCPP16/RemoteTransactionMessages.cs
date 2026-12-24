/*
 * OCPP.Core - https://github.com/dallmann-consulting/OCPP.Core
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 */
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace OCPP.Core.Server.Messages_OCPP16
{
    public class RemoteStartTransactionRequest
    {
        [JsonProperty("connectorId")]
        public int ConnectorId { get; set; }

        [JsonProperty("idTag", Required = Required.Always)]
        public string IdTag { get; set; }
    }

    public class RemoteStopTransactionRequest
    {
        [JsonProperty("transactionId", Required = Required.Always)]
        public int TransactionId { get; set; }
    }

    /// <summary>
    /// RemoteStartTransaction.conf and RemoteStopTransaction.conf are identical
    /// </summary>
    public class RemoteStartStopTransactionResponse
    {
        [JsonProperty("status", Required = Required.Always)]
        [JsonConverter(typeof(StringEnumConverter))]
        public RemoteStartStopStatus Status { get; set; }
    }

    public enum RemoteStartStopStatus
    {
        Accepted = 0,
        Rejected = 1
    }
}
