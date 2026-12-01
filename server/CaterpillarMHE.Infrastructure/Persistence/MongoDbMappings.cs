using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Domain.Enums;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.IdGenerators;
using MongoDB.Bson.Serialization.Serializers;

namespace CaterpillarMHE.Infrastructure.Persistence;

public sealed class RoadDirectionalityBsonSerializer : SerializerBase<RoadDirectionality>
{
    public override RoadDirectionality Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        var type = context.Reader.GetCurrentBsonType();
        if (type == BsonType.String)
        {
            string val = context.Reader.ReadString();
            return string.Equals(val, "oneway", StringComparison.OrdinalIgnoreCase)
                ? RoadDirectionality.Oneway
                : RoadDirectionality.Bidirectional;
        }
        if (type == BsonType.Int32)
        {
            return (RoadDirectionality)context.Reader.ReadInt32();
        }
        context.Reader.SkipValue();
        return RoadDirectionality.Bidirectional;
    }

    public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, RoadDirectionality value)
    {
        context.Writer.WriteString(value == RoadDirectionality.Oneway ? "oneway" : "bidirectional");
    }
}

public static class MongoDbMappings
{
    private static int _initialized;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _initialized, 1) == 1)
        {
            return;
        }

        if (!BsonClassMap.IsClassMapRegistered(typeof(NoTruckZone)))
        {
            BsonClassMap.RegisterClassMap<NoTruckZone>(cm =>
            {
                cm.AutoMap();
                cm.SetIgnoreExtraElements(true);
                cm.MapMember(x => x.StartCoords).SetElementName("startCoords");
                cm.MapMember(x => x.EndCoords).SetElementName("endCoords");
                cm.MapMember(x => x.Label).SetElementName("label");
            });
        }

        if (!BsonClassMap.IsClassMapRegistered(typeof(Road)))
        {
            BsonClassMap.RegisterClassMap<Road>(cm =>
            {
                cm.AutoMap();
                cm.SetIgnoreExtraElements(true);
                cm.MapIdMember(x => x.ObjectId)
                    .SetIdGenerator(StringObjectIdGenerator.Instance)
                    .SetSerializer(new StringSerializer(BsonType.ObjectId))
                    .SetIgnoreIfNull(true);
                cm.MapMember(x => x.Id).SetElementName("id").SetIgnoreIfNull(true);
                cm.MapMember(x => x.RoadId).SetElementName("roadId");
                cm.MapMember(x => x.Name).SetElementName("name").SetIgnoreIfNull(true);
                cm.MapMember(x => x.RoadName).SetElementName("roadName");
                cm.MapMember(x => x.Points).SetElementName("points");
                cm.MapMember(x => x.Directionality)
                    .SetElementName("directionality")
                    .SetSerializer(new RoadDirectionalityBsonSerializer());
                cm.MapMember(x => x.FlowDirection).SetElementName("flowDirection").SetIgnoreIfNull(true);
                cm.MapMember(x => x.Description).SetElementName("description").SetIgnoreIfNull(true);
                cm.MapMember(x => x.ConnectedRoads).SetElementName("connectedRoads");
                cm.MapMember(x => x.NoTruckZone).SetElementName("noTruckZone").SetIgnoreIfNull(true);
                cm.MapMember(x => x.CreatedAt).SetElementName("createdAt");
                cm.MapMember(x => x.UpdatedAt).SetElementName("updatedAt");
            });
        }

        if (!BsonClassMap.IsClassMapRegistered(typeof(GpsObservation)))
        {
            BsonClassMap.RegisterClassMap<GpsObservation>(cm =>
            {
                cm.AutoMap();
                cm.SetIgnoreExtraElements(true);
                cm.MapIdMember(x => x.ObjectId)
                    .SetIdGenerator(StringObjectIdGenerator.Instance)
                    .SetSerializer(new StringSerializer(BsonType.ObjectId))
                    .SetIgnoreIfNull(true);
                cm.MapMember(x => x.VehicleId).SetElementName("vehicleId");
                cm.MapMember(x => x.Latitude).SetElementName("latitude");
                cm.MapMember(x => x.Longitude).SetElementName("longitude");
                cm.MapMember(x => x.Timestamp).SetElementName("timestamp");
                cm.MapMember(x => x.Speed).SetElementName("speed");
                cm.MapMember(x => x.Heading).SetElementName("heading");
                cm.MapMember(x => x.Accuracy).SetElementName("accuracy");
                cm.MapMember(x => x.Source).SetElementName("source").SetIgnoreIfNull(true);
                cm.MapMember(x => x.FetchId).SetElementName("fetchId").SetIgnoreIfNull(true);
                cm.MapMember(x => x.FetchedAt).SetElementName("fetchedAt").SetIgnoreIfNull(true);
                cm.MapMember(x => x.IsDuplicate).SetElementName("isDuplicate").SetDefaultValue(false);
                cm.MapMember(x => x.CreatedAt).SetElementName("createdAt");
                cm.MapMember(x => x.UpdatedAt).SetElementName("updatedAt");
            });
        }

        if (!BsonClassMap.IsClassMapRegistered(typeof(VehicleState)))
        {
            BsonClassMap.RegisterClassMap<VehicleState>(cm =>
            {
                cm.AutoMap();
                cm.SetIgnoreExtraElements(true);
                cm.MapIdMember(x => x.ObjectId)
                    .SetIdGenerator(StringObjectIdGenerator.Instance)
                    .SetSerializer(new StringSerializer(BsonType.ObjectId))
                    .SetIgnoreIfNull(true);
                cm.MapMember(x => x.VehicleId).SetElementName("vehicleId");
                cm.MapMember(x => x.Latitude).SetElementName("latitude");
                cm.MapMember(x => x.Longitude).SetElementName("longitude");
                cm.MapMember(x => x.RawLatitude).SetElementName("rawLatitude");
                cm.MapMember(x => x.RawLongitude).SetElementName("rawLongitude");
                cm.MapMember(x => x.RoadId).SetElementName("roadId");
                cm.MapMember(x => x.RoadName).SetElementName("roadName");
                cm.MapMember(x => x.Heading).SetElementName("heading");
                cm.MapMember(x => x.Speed).SetElementName("speed");
                cm.MapMember(x => x.TrackingStatus)
                    .SetElementName("trackingStatus")
                    .SetSerializer(new EnumSerializer<TrackingStatus>(BsonType.String));
                cm.MapMember(x => x.ConfidenceScore).SetElementName("confidenceScore");
                cm.MapMember(x => x.IsSnapped).SetElementName("isSnapped");
                cm.MapMember(x => x.Timestamp).SetElementName("timestamp");
                cm.MapMember(x => x.CreatedAt).SetElementName("createdAt");
                cm.MapMember(x => x.UpdatedAt).SetElementName("updatedAt");
            });
        }

        if (!BsonClassMap.IsClassMapRegistered(typeof(TrackingHistory)))
        {
            BsonClassMap.RegisterClassMap<TrackingHistory>(cm =>
            {
                cm.AutoMap();
                cm.SetIgnoreExtraElements(true);
                cm.MapIdMember(x => x.ObjectId)
                    .SetIdGenerator(StringObjectIdGenerator.Instance)
                    .SetSerializer(new StringSerializer(BsonType.ObjectId))
                    .SetIgnoreIfNull(true);
                cm.MapMember(x => x.VehicleId).SetElementName("vehicleId");
                cm.MapMember(x => x.Latitude).SetElementName("latitude");
                cm.MapMember(x => x.Longitude).SetElementName("longitude");
                cm.MapMember(x => x.RawLatitude).SetElementName("rawLatitude");
                cm.MapMember(x => x.RawLongitude).SetElementName("rawLongitude");
                cm.MapMember(x => x.RoadId).SetElementName("roadId");
                cm.MapMember(x => x.RoadName).SetElementName("roadName");
                cm.MapMember(x => x.SegmentId).SetElementName("segmentId").SetIgnoreIfNull(true);
                cm.MapMember(x => x.RoadPath).SetElementName("roadPath").SetIgnoreIfNull(true);
                cm.MapMember(x => x.Heading).SetElementName("heading");
                cm.MapMember(x => x.Speed).SetElementName("speed");
                cm.MapMember(x => x.TrackingStatus)
                    .SetElementName("trackingStatus")
                    .SetSerializer(new EnumSerializer<TrackingStatus>(BsonType.String));
                cm.MapMember(x => x.ConfidenceScore).SetElementName("confidenceScore");
                cm.MapMember(x => x.IsSnapped).SetElementName("isSnapped");
                cm.MapMember(x => x.Source).SetElementName("source").SetIgnoreIfNull(true);
                cm.MapMember(x => x.FetchId).SetElementName("fetchId").SetIgnoreIfNull(true);
                cm.MapMember(x => x.Timestamp).SetElementName("timestamp");
                cm.MapMember(x => x.CreatedAt).SetElementName("createdAt");
                cm.MapMember(x => x.UpdatedAt).SetElementName("updatedAt");
            });
        }

        if (!BsonClassMap.IsClassMapRegistered(typeof(GpsApiFetchedItem)))
        {
            BsonClassMap.RegisterClassMap<GpsApiFetchedItem>(cm =>
            {
                cm.AutoMap();
                cm.SetIgnoreExtraElements(true);
                cm.MapMember(x => x.VehicleId).SetElementName("vehicleId");
                cm.MapMember(x => x.Latitude).SetElementName("latitude");
                cm.MapMember(x => x.Longitude).SetElementName("longitude");
                cm.MapMember(x => x.Speed).SetElementName("speed");
                cm.MapMember(x => x.Heading).SetElementName("heading");
                cm.MapMember(x => x.Accuracy).SetElementName("accuracy");
                cm.MapMember(x => x.Timestamp).SetElementName("timestamp");
                cm.MapMember(x => x.Status).SetElementName("status");
            });
        }

        if (!BsonClassMap.IsClassMapRegistered(typeof(GpsApiFetchLog)))
        {
            BsonClassMap.RegisterClassMap<GpsApiFetchLog>(cm =>
            {
                cm.AutoMap();
                cm.SetIgnoreExtraElements(true);
                cm.MapIdMember(x => x.ObjectId)
                    .SetIdGenerator(StringObjectIdGenerator.Instance)
                    .SetSerializer(new StringSerializer(BsonType.ObjectId))
                    .SetIgnoreIfNull(true);
                cm.MapMember(x => x.FetchId).SetElementName("fetchId");
                cm.MapMember(x => x.Source).SetElementName("source");
                cm.MapMember(x => x.TargetHost).SetElementName("targetHost");
                cm.MapMember(x => x.HttpStatusCode).SetElementName("httpStatusCode");
                cm.MapMember(x => x.Success).SetElementName("success");
                cm.MapMember(x => x.FetchedCount).SetElementName("fetchedCount");
                cm.MapMember(x => x.IngestedCount).SetElementName("ingestedCount");
                cm.MapMember(x => x.SkippedDuplicateCount).SetElementName("skippedDuplicateCount");
                cm.MapMember(x => x.InvalidCount).SetElementName("invalidCount");
                cm.MapMember(x => x.VehicleIds).SetElementName("vehicleIds");
                cm.MapMember(x => x.Items).SetElementName("items");
                cm.MapMember(x => x.Error).SetElementName("error");
                cm.MapMember(x => x.FetchedAt).SetElementName("fetchedAt");
            });
        }
    }
}
