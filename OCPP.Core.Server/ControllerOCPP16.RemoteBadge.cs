/*
 * OCPP.Core - https://github.com/dallmann-consulting/OCPP.Core
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 */
using System;
using System.Linq;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using OCPP.Core.Database;
using OCPP.Core.Server.Messages_OCPP16;

namespace OCPP.Core.Server
{
    public partial class ControllerOCPP16
    {
        public const string RemoteStart = "RemoteStartTransaction";
        public const string RemoteStop = "RemoteStopTransaction";

        /// <summary>
        /// Builds the request that does what presenting a charge tag would do on this connector:
        /// stop the running transaction, or start a new one with the charge tag that was used last.
        /// Returns null when there is nothing to stop and no charge tag is known.
        /// </summary>
        public OCPPMessage CreateRemoteBadgeRequest(int connectorId)
        {
            // Only the latest transaction counts: older ones without stop time were never closed by the charger
            Transaction last = DbContext.Transactions
                .Where(t => t.ChargePointId == ChargePointStatus.Id && t.ConnectorId == connectorId)
                .OrderByDescending(t => t.TransactionId)
                .FirstOrDefault();

            string action;
            object request;
            if (last != null && !last.StopTime.HasValue)
            {
                action = RemoteStop;
                request = new RemoteStopTransactionRequest() { TransactionId = last.TransactionId };
            }
            else if (!string.IsNullOrWhiteSpace(last?.StartTagId))
            {
                action = RemoteStart;
                request = new RemoteStartTransactionRequest() { ConnectorId = connectorId, IdTag = last.StartTagId };
            }
            else
            {
                return null;
            }

            return new OCPPMessage()
            {
                MessageType = "2",
                Action = action,
                UniqueId = Guid.NewGuid().ToString("N"),
                JsonPayload = JsonConvert.SerializeObject(request)
            };
        }

        /// <summary>
        /// Processes the answer to a remote start/stop. The result never contains the charge tag.
        /// </summary>
        public void HandleRemoteBadge(OCPPMessage msgIn, OCPPMessage msgOut)
        {
            try
            {
                string status = DeserializeMessage<RemoteStartStopTransactionResponse>(msgIn).Status.ToString();
                Logger.LogInformation("HandleRemoteBadge => ChargePoint={0} / {1} => {2}", ChargePointStatus?.Id, msgOut.Action, status);
                WriteMessageLog(ChargePointStatus?.Id, null, msgOut.Action, status, msgIn.ErrorCode);

                string actie = msgOut.Action == RemoteStop ? "stop" : "start";
                msgOut.TaskCompletionSource?.TrySetResult(JsonConvert.SerializeObject(new { actie, status }));
            }
            catch (Exception exp)
            {
                Logger.LogError(exp, "HandleRemoteBadge => Exception: {0}", exp.Message);
                msgOut.TaskCompletionSource?.TrySetException(exp);
            }
        }
    }
}
