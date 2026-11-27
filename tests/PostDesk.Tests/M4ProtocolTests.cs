using System.Buffers.Binary;
using System.Text;
using PostDesk.Core.Models;
using PostDesk.Protocols.GraphQL;
using PostDesk.Protocols.Grpc;
using PostDesk.Protocols.Kafka;
using PostDesk.Protocols.Mcp;
using PostDesk.Protocols.Mqtt;
using PostDesk.Protocols.Soap;
using PostDesk.Protocols.SocketIO;

namespace PostDesk.Tests;

public class M4ProtocolTests
{
    [Fact]
    public void DynamicProtoCodec_ParsesProtoAndRoundTripsJsonToWireFormat()
    {
        const string proto = """
            syntax = "proto3";
            package logistics.v1;

            service ShipmentService {
              rpc WatchShipment (ShipmentRequest) returns (stream ShipmentEvent);
            }

            message ShipmentRequest {
              string shipmentId = 1;
              bool includeEvents = 2;
              int32 limit = 3;
            }
            """;

        var schema = DynamicProtoCodec.ParseProto(proto);
        Assert.Equal("logistics.v1", schema.Package);
        Assert.Single(schema.Services);
        Assert.Equal("logistics.v1.ShipmentService", schema.Services[0].FullName);
        Assert.True(schema.Services[0].Methods[0].ServerStreaming);

        var msgType = schema.Messages["ShipmentRequest"];
        const string json = """{"shipmentId":"CMDU-008142","includeEvents":true,"limit":25}""";
        var wire = DynamicProtoCodec.EncodeJsonToProtobuf(json, msgType, schema);
        Assert.NotEmpty(wire);

        var decoded = DynamicProtoCodec.DecodeProtobufToJson(wire, msgType, schema);
        Assert.Contains("CMDU-008142", decoded);
        Assert.Contains("true", decoded);
        Assert.Contains("25", decoded);
    }

    [Fact]
    public void GraphQLClient_ParsesIntrospectionSchema()
    {
        const string introspectionJson = """
            {
              "data": {
                "__schema": {
                  "queryType": { "name": "Query" },
                  "mutationType": { "name": "Mutation" },
                  "types": [
                    {
                      "name": "Query",
                      "kind": "OBJECT",
                      "fields": [
                        {
                          "name": "shipment",
                          "description": "Find shipment by ID",
                          "type": { "kind": "NON_NULL", "ofType": { "kind": "OBJECT", "name": "Shipment" } }
                        }
                      ]
                    },
                    {
                      "name": "Mutation",
                      "kind": "OBJECT",
                      "fields": [
                        {
                          "name": "createQuote",
                          "description": "Create spot quote",
                          "type": { "kind": "OBJECT", "name": "Quote" }
                        }
                      ]
                    }
                  ]
                }
              }
            }
            """;

        var summary = GraphQLClient.ParseIntrospectionResponse(introspectionJson);
        Assert.Single(summary.Queries);
        Assert.Equal("shipment", summary.Queries[0].Name);
        Assert.Equal("Shipment!", summary.Queries[0].TypeName);
        Assert.Single(summary.Mutations);
        Assert.Equal("createQuote", summary.Mutations[0].Name);
    }

    [Fact]
    public void SocketIOClient_BuildsUrlAndParsesEventFrame()
    {
        var url = SocketIOClient.BuildSocketIOUrl("https://realtime.example.test", "/socket.io/", 4);
        Assert.Equal("wss://realtime.example.test/socket.io/?EIO=4&transport=websocket", url);

        var parsed = SocketIOClient.TryParseSocketIOEventFrame("""42["shipment.updated",{"id":"CMDU-1"}]""");
        Assert.NotNull(parsed);
        Assert.Equal("shipment.updated", parsed!.Value.EventName);
        Assert.Contains("CMDU-1", parsed.Value.Payload);
    }

    [Fact]
    public void MqttClientSession_BuildsValidV5PacketsAndParsesBrokerUri()
    {
        var (host, port, tls) = MqttClientSession.ParseBrokerUri("mqtts://broker.example.test");
        Assert.Equal("broker.example.test", host);
        Assert.Equal(8883, port);
        Assert.True(tls);

        var connect = MqttClientSession.BuildConnectPacket("postdesk-1", useMqtt5: true, "u", "p", 30);
        Assert.Equal(0x10, connect[0]);

        var sub = MqttClientSession.BuildSubscribePacket(1, "shipment/+/events", 1, useMqtt5: true);
        Assert.Equal(0x82, sub[0]);

        var pub = MqttClientSession.BuildPublishPacket("shipment/1", Encoding.UTF8.GetBytes("{}"), 1, retain: true, packetId: 2, useMqtt5: true);
        Assert.Equal(0x33, pub[0]); // PUBLISH + QoS1 + Retain
    }

    [Fact]
    public void SoapWsdlClient_ParsesWsdlAndGeneratesSoapRequest()
    {
        const string wsdl = """
            <definitions xmlns="http://schemas.xmlsoap.org/wsdl/"
                         xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/"
                         targetNamespace="http://logistics.example.test/soap">
              <portType name="QuotePort">
                <operation name="GetQuote" />
              </portType>
              <binding name="QuoteBinding" type="QuotePort">
                <operation name="GetQuote">
                  <soap:operation soapAction="http://logistics.example.test/soap/GetQuote" />
                </operation>
              </binding>
              <service name="QuoteService">
                <port name="QuotePort" binding="QuoteBinding">
                  <soap:address location="https://api.example.test/soap" />
                </port>
              </service>
            </definitions>
            """;

        var ops = SoapWsdlClient.ParseWsdl(wsdl);
        Assert.Single(ops);
        var req = SoapWsdlClient.ToRequestDefinition(ops[0]);
        Assert.Equal(RequestProtocol.Soap, req.Protocol);
        Assert.Equal("https://api.example.test/soap", req.Url);
        Assert.Contains(req.Headers, h => h.Key == "SOAPAction" && h.Value.Contains("GetQuote"));
        Assert.Contains("tns:GetQuote", req.Body.Raw);
    }

    [Fact]
    public void KafkaWireClient_ParsesMetadataV0Response()
    {
        var (host, port) = KafkaWireClient.ParseBootstrap("kafka.local:9093");
        Assert.Equal("kafka.local", host);
        Assert.Equal(9093, port);

        // Craft minimal Kafka Metadata v0 response: corrId=1, 1 broker (id=0, "b1", 9092), 1 topic ("orders", 0 partitions)
        using var ms = new MemoryStream();
        void W32(int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); ms.Write(b); }
        void W16(short v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteInt16BigEndian(b, v); ms.Write(b); }
        void WStr(string s) { var bytes = Encoding.UTF8.GetBytes(s); W16((short)bytes.Length); ms.Write(bytes); }

        W32(1); // correlationId
        W32(1); // 1 broker
        W32(0); WStr("b1"); W32(9092);
        W32(1); // 1 topic
        W16(0); WStr("orders"); W32(0);

        var meta = KafkaWireClient.ParseMetadataV0Response(ms.ToArray());
        Assert.Single(meta.Brokers);
        Assert.Equal("b1", meta.Brokers[0].Host);
        Assert.Equal(["orders"], meta.Topics);
    }

    [Fact]
    public void McpClient_ParsesToolsListResponse()
    {
        const string rpc = """
            {"jsonrpc":"2.0","id":1,"result":{"tools":[{"name":"list_shipments","description":"List active shipments","inputSchema":{"type":"object"}}]}}
            """;
        var tools = McpClient.ParseToolsListResponse(rpc);
        Assert.Single(tools);
        Assert.Equal("list_shipments", tools[0].Name);
    }
}
