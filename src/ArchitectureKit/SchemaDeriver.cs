using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ArchitectureKit;

// Derives the schema of a type by the rules of the kit, which are fixed, since a registered schema
// cannot be changed.
//
// What a type is written as is taken from the contract System.Text.Json builds for it with the
// options of the kit: which properties are written, under which names, in which order, and by
// which converter. That way the schema describes what the serializer writes, rather than a second
// reading of the same attributes that could drift apart from it. What the contract does not tell
// is read from the attributes and the nullable annotations of the members: whether a property is
// left out when it is null or has its default value, and whether it may be null at all.
//
// A deriver is used for one derivation only, since it remembers the types it is deriving, to
// refuse a recursive type instead of never ending, and since a NullabilityInfoContext must not be
// shared between threads.
internal sealed class SchemaDeriver
{
    private static readonly HashSet<Type> _integerTypes =
    [
        typeof(sbyte), typeof(byte), typeof(short), typeof(ushort),
        typeof(int), typeof(uint), typeof(long), typeof(ulong),
    ];

    private static readonly HashSet<Type> _plainStringTypes =
    [
        typeof(string), typeof(char), typeof(Guid), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan), typeof(Uri),
    ];

    // These types are written as JSON of any kind, so their schema allows any value.
    private static readonly HashSet<Type> _anyValueTypes = [typeof(object), typeof(JsonElement), typeof(JsonNode)];

    // The keys of a dictionary are written as property names, which System.Text.Json supports for
    // these types only. A DateTime is not among them for the same reason it is refused as a value.
    private static readonly HashSet<Type> _keyTypes =
    [
        typeof(string), typeof(char), typeof(bool),
        typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
        typeof(float), typeof(double), typeof(decimal),
        typeof(Guid), typeof(DateTimeOffset), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan), typeof(Uri),
    ];

    private readonly NullabilityInfoContext _nullabilityContext = new();

    private readonly HashSet<Type> _typesInProgress = [];

    // Describes the structure of a type, without its own schema, so that an own schema can start
    // from the derived one. This is what Schemas.Derive does.
    public static JsonObject DeriveStructure(Type type) => new SchemaDeriver().DescribeTopLevel(type, isOwnSchemaUsed: false);

    // Describes a type by its own schema, if it has one, and by its structure otherwise. This is
    // what the schema of an event is.
    public static JsonObject DeriveOwnSchemaOrStructure(Type type) => new SchemaDeriver().DescribeTopLevel(type, isOwnSchemaUsed: true);

    // A type that is asked for directly carries no nullable annotation, since a type argument
    // loses it, so a reference type is described as it is written, which is never null. A
    // nullable value type, such as int?, says so itself.
    private JsonObject DescribeTopLevel(Type type, bool isOwnSchemaUsed)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlyingType)
        {
            return WithNull(Describe(underlyingType, nullability: null, numberHandling: null, path: null, isOwnSchemaUsed: true));
        }

        return Describe(type, nullability: null, numberHandling: null, path: null, isOwnSchemaUsed);
    }

    // Describes a value as it appears in a property, in a collection, or in a dictionary, where
    // it may be null if it is declared so. A property that is left out when it is null is never
    // null when it is there.
    private JsonObject DescribeOccurrence(Type type, NullabilityInfo? nullability, JsonNumberHandling? numberHandling, string? path, bool isOptional)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlyingType)
        {
            var underlyingSchema = Describe(underlyingType, nullability?.GenericTypeArguments.FirstOrDefault(), numberHandling, path);

            return isOptional ? underlyingSchema : WithNull(underlyingSchema);
        }

        var schema = Describe(type, nullability, numberHandling, path);

        return !isOptional && IsNullAllowed(type, nullability) ? WithNull(schema) : schema;
    }

    // A reference type may be null unless it is annotated as not null. Without an annotation, as
    // in code without a nullable context, nothing keeps it from being null.
    private static bool IsNullAllowed(Type type, NullabilityInfo? nullability) =>
        !type.IsValueType && nullability?.ReadState != NullabilityState.NotNull;

    // Describes a value that is not null.
    private JsonObject Describe(Type type, NullabilityInfo? nullability, JsonNumberHandling? numberHandling, string? path, bool isOwnSchemaUsed = true)
    {
        RefuseInheritedOwnSchema(type, path);

        if (isOwnSchemaUsed && GetOwnSchema(type, path) is { } ownSchema)
        {
            return ownSchema;
        }

        if (!_typesInProgress.Add(type))
        {
            throw new SchemaRefusal(type, path, "is recursive", OwnSchemaHint(type));
        }

        try
        {
            return DescribeStructure(type, nullability, numberHandling, path);
        }
        finally
        {
            _typesInProgress.Remove(type);
        }
    }

    private JsonObject DescribeStructure(Type type, NullabilityInfo? nullability, JsonNumberHandling? numberHandling, string? path)
    {
        // A DateTime whose kind is unspecified is written without an offset, which the format
        // date-time does not allow, and a plain string would accept times that mean different
        // instants depending on where they are read.
        if (type == typeof(DateTime))
        {
            throw new SchemaRefusal(type, path, "may be written without an offset", "Use 'System.DateTimeOffset' instead.");
        }

        // A byte array is written as a base64 string, rather than as an array of numbers.
        if (type == typeof(byte[]))
        {
            return OfType("string");
        }

        var typeInfo = GetTypeInfo(type, path);

        if (typeInfo.PolymorphismOptions is not null)
        {
            throw new SchemaRefusal(type, path, "is polymorphic", OwnSchemaHint(type));
        }

        return typeInfo.Kind switch
        {
            JsonTypeInfoKind.Object => DescribeObject(type, typeInfo, path),
            JsonTypeInfoKind.Enumerable => DescribeArray(type, typeInfo, nullability, numberHandling, path),
            JsonTypeInfoKind.Dictionary => DescribeDictionary(type, typeInfo, nullability, numberHandling, path),
            _ => DescribeValue(type, numberHandling, path),
        };
    }

    private static JsonTypeInfo GetTypeInfo(Type type, string? path)
    {
        try
        {
            return JsonFormat.Options.GetTypeInfo(type);
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            // The serializer refuses a type whose contract contradicts itself, such as two
            // properties with the same name, and explains why, so its exception is kept.
            throw new SchemaRefusal(type, path, "cannot be written as JSON", hint: null, exception);
        }
    }

    private JsonObject DescribeObject(Type type, JsonTypeInfo typeInfo, string? path)
    {
        // The serializer writes an interface or an abstract class with the properties it declares,
        // and leaves out those of the type the value actually has.
        if (type.IsInterface)
        {
            throw new SchemaRefusal(type, path, "is an interface", "Use a concrete type instead.");
        }

        if (type.IsAbstract)
        {
            throw new SchemaRefusal(type, path, "is abstract", "Use a concrete type instead.");
        }

        if (UnwrittenData.Of(typeInfo) is { } unwritten)
        {
            throw new SchemaRefusal(type, path, unwritten.Predicate, unwritten.SchemaHint);
        }

        // Extension data is written as properties of any name next to the declared ones, so the
        // properties of the object cannot be listed.
        if (typeInfo.Properties.Any(property => property.IsExtensionData))
        {
            throw new SchemaRefusal(type, path, "has a property for extension data", OwnSchemaHint(type));
        }

        var properties = new JsonObject();
        var required = new JsonArray();

        foreach (var property in typeInfo.Properties)
        {
            // A property without a getter is not written: it is either ignored, or it can only be
            // set.
            if (property.Get is null)
            {
                continue;
            }

            var member = property.AttributeProvider as MemberInfo;
            var ignoreCondition = member?.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition;

            if (ignoreCondition is JsonIgnoreCondition.WhenWriting)
            {
                continue;
            }

            var isOptional = ignoreCondition is JsonIgnoreCondition.WhenWritingNull or JsonIgnoreCondition.WhenWritingDefault;
            var propertyPath = path is null ? property.Name : $"{path}.{property.Name}";

            properties[property.Name] = DescribeProperty(property, member, typeInfo, propertyPath, isOptional);

            if (!isOptional)
            {
                required.Add(JsonValue.Create(property.Name));
            }
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
        };

        if (required.Count > 0)
        {
            schema["required"] = required;
        }

        return schema;
    }

    private JsonObject DescribeProperty(JsonPropertyInfo property, MemberInfo? member, JsonTypeInfo declaringTypeInfo, string path, bool isOptional)
    {
        var nullability = member switch
        {
            PropertyInfo propertyInfo => _nullabilityContext.Create(propertyInfo),
            FieldInfo fieldInfo => _nullabilityContext.Create(fieldInfo),
            _ => null,
        };

        if (member?.GetCustomAttribute<JsonConverterAttribute>(inherit: false) is { } converterAttribute)
        {
            return DescribeConvertedProperty(property.PropertyType, converterAttribute, path, isOptional);
        }

        // A number handling on the property takes precedence over one on the type that declares
        // it, as it does for the serializer.
        var numberHandling = property.NumberHandling ?? declaringTypeInfo.NumberHandling;

        return DescribeOccurrence(property.PropertyType, nullability, numberHandling, path, isOptional);
    }

    // A converter on a property takes precedence over the own schema of the type of the property,
    // so it cannot be described, except for the converters of System.Text.Json for enums, which
    // write what is known.
    private static JsonObject DescribeConvertedProperty(Type propertyType, JsonConverterAttribute converterAttribute, string path, bool isOptional)
    {
        var underlyingType = Nullable.GetUnderlyingType(propertyType);

        if ((underlyingType ?? propertyType).IsEnum && DescribeEnumConverter(converterAttribute.ConverterType) is { } enumSchema)
        {
            return underlyingType is not null && !isOptional ? WithNull(enumSchema) : enumSchema;
        }

        throw new SchemaRefusal(
            type: null,
            path,
            "is written by a converter of its own",
            "Put the converter on the type of the property instead, and give that type its own schema by implementing 'ArchitectureKit.IDescribesSchema'.");
    }

    private JsonObject DescribeArray(Type type, JsonTypeInfo typeInfo, NullabilityInfo? nullability, JsonNumberHandling? numberHandling, string? path)
    {
        // The serializer gives every collection an element type, which is object for a collection
        // that is not generic.
        var elementType = typeInfo.ElementType ?? typeof(object);
        var elementNullability = GetElementNullability(type, elementType, nullability, isDictionary: false);

        return new JsonObject
        {
            ["type"] = "array",
            ["items"] = DescribeOccurrence(elementType, elementNullability, numberHandling, path, isOptional: false),
        };
    }

    private JsonObject DescribeDictionary(Type type, JsonTypeInfo typeInfo, NullabilityInfo? nullability, JsonNumberHandling? numberHandling, string? path)
    {
        var keyType = typeInfo.KeyType ?? typeof(string);

        if (keyType == typeof(DateTime))
        {
            throw new SchemaRefusal(type, path, "has keys of the type 'System.DateTime', which may be written without an offset", "Use 'System.DateTimeOffset' instead.");
        }

        if (!keyType.IsEnum && !_keyTypes.Contains(keyType))
        {
            throw new SchemaRefusal(type, path, $"has keys of the type '{TypeNames.Of(keyType)}', which are not supported", hint: null);
        }

        var valueType = typeInfo.ElementType ?? typeof(object);
        var valueNullability = GetElementNullability(type, valueType, nullability, isDictionary: true);

        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = DescribeOccurrence(valueType, valueNullability, numberHandling, path, isOptional: false),
        };
    }

    // The nullable annotations of the elements are those of the generic arguments of the
    // collection, such as the string? of List<string?>, or of the element type of an array. A
    // collection whose elements are not one of its generic arguments carries no annotation for
    // them, so they are treated like code without a nullable context.
    private static NullabilityInfo? GetElementNullability(Type type, Type elementType, NullabilityInfo? nullability, bool isDictionary)
    {
        if (nullability is null)
        {
            return null;
        }

        if (type.IsArray)
        {
            return nullability.ElementType;
        }

        var genericArguments = type.IsGenericType ? type.GetGenericArguments() : [];
        var expectedCount = isDictionary ? 2 : 1;
        var position = expectedCount - 1;

        if (genericArguments.Length != expectedCount ||
            genericArguments[position] != elementType ||
            nullability.GenericTypeArguments.Length != expectedCount)
        {
            return null;
        }

        return nullability.GenericTypeArguments[position];
    }

    // Describes a value that the serializer writes with a converter rather than as an object, an
    // array, or a dictionary. Only the converters of System.Text.Json whose output is known are
    // described; any other type is refused, rather than guessed at.
    private static JsonObject DescribeValue(Type type, JsonNumberHandling? numberHandling, string? path)
    {
        if (type.IsEnum)
        {
            return DescribeEnum(type, path);
        }

        if (type.GetCustomAttribute<JsonConverterAttribute>(inherit: false) is not null)
        {
            throw new SchemaRefusal(type, path, "is written by a converter of its own", OwnSchemaHint(type));
        }

        var isWrittenAsText = numberHandling?.HasFlag(JsonNumberHandling.WriteAsString) ?? false;

        if (_integerTypes.Contains(type))
        {
            return OfType(isWrittenAsText ? "string" : "integer");
        }

        if (type == typeof(float) || type == typeof(double))
        {
            if (isWrittenAsText)
            {
                return OfType("string");
            }

            // A named literal, such as NaN, is written as a string, while every other value is
            // written as a number.
            if (numberHandling?.HasFlag(JsonNumberHandling.AllowNamedFloatingPointLiterals) ?? false)
            {
                throw new SchemaRefusal(type: null, path, "may be written as a named floating-point literal such as \"NaN\"", hint: null);
            }

            return OfType("number");
        }

        if (type == typeof(decimal))
        {
            return OfType(isWrittenAsText ? "string" : "number");
        }

        if (type == typeof(bool))
        {
            return OfType("boolean");
        }

        if (type == typeof(DateTimeOffset))
        {
            return new JsonObject { ["type"] = "string", ["format"] = "date-time" };
        }

        // The serializer writes these types as text, but in formats of its own, which none of the
        // formats of JSON Schema matches exactly: a TimeSpan, for example, is written as
        // "01:30:00" rather than as an ISO 8601 duration.
        if (_plainStringTypes.Contains(type))
        {
            return OfType("string");
        }

        if (_anyValueTypes.Contains(type))
        {
            return new JsonObject();
        }

        throw new SchemaRefusal(type, path, "is not supported", "Use a supported type, or a type with its own schema, instead.");
    }

    // An enum is written as text by the options of the kit, unless it has a converter of its own.
    // Its members are not listed, so that adding a member does not change the schema.
    private static JsonObject DescribeEnum(Type type, string? path)
    {
        if (type.GetCustomAttribute<JsonConverterAttribute>(inherit: false) is not { } converterAttribute)
        {
            return OfType("string");
        }

        return DescribeEnumConverter(converterAttribute.ConverterType) ??
            throw new SchemaRefusal(type, path, "is written by a converter of its own", hint: null);
    }

    private static JsonObject? DescribeEnumConverter(Type? converterType)
    {
        if (converterType is null)
        {
            return null;
        }

        var converterDefinition = converterType.IsGenericType ? converterType.GetGenericTypeDefinition() : converterType;

        if (converterDefinition == typeof(JsonStringEnumConverter) || converterDefinition == typeof(JsonStringEnumConverter<>))
        {
            return OfType("string");
        }

        if (converterDefinition == typeof(JsonNumberEnumConverter<>))
        {
            return OfType("integer");
        }

        return null;
    }

    // Returns a copy of the own schema of a type, if it has one, so that neither the caller nor
    // the kit changes the schema the type returns, which may be the same instance every time.
    private static JsonObject? GetOwnSchema(Type type, string? path)
    {
        if (!HasOwnSchema(type))
        {
            return null;
        }

        if (GetOwnSchemaGetter(type).Invoke(null, null) is not JsonObject ownSchema)
        {
            throw new SchemaRefusal(type, path, "returns null as its own schema", hint: null);
        }

        return ownSchema.DeepClone().AsObject();
    }

    // A class inherits the own schema of its base class, which describes the base class alone,
    // while the serializer writes the properties of the derived class as well. The schema would not
    // describe what is written, and it cannot be changed once it is registered.
    private static void RefuseInheritedOwnSchema(Type type, string? path)
    {
        if (!HasOwnSchema(type))
        {
            return;
        }

        var declaringType = GetOwnSchemaGetter(type).DeclaringType;

        if (declaringType is null || declaringType == type)
        {
            return;
        }

        throw new SchemaRefusal(
            type,
            path,
            $"inherits its own schema from '{TypeNames.Of(declaringType)}', and that schema describes '{TypeNames.Of(declaringType)}' alone",
            $"Give '{TypeNames.Of(type)}' its own schema, or use composition instead of inheritance.");
    }

    // An interface cannot be asked for its own schema, since the serializer writes the value it
    // holds, so it is described as if it had none.
    private static bool HasOwnSchema(Type type) => !type.IsInterface && typeof(IDescribesSchema).IsAssignableFrom(type);

    // The interface map tells which method implements the schema for the type, and so which type
    // declares it, even if the implementation is explicit or comes from a base class.
    private static MethodInfo GetOwnSchemaGetter(Type type) =>
        type.GetInterfaceMap(typeof(IDescribesSchema)).TargetMethods.Single();

    private static string OwnSchemaHint(Type type) =>
        $"Give '{TypeNames.Of(type)}' its own schema by implementing 'ArchitectureKit.IDescribesSchema'.";

    private static JsonObject OfType(string type) => new() { ["type"] = type };

    private static JsonObject WithNull(JsonObject schema) => new()
    {
        ["anyOf"] = new JsonArray(schema, new JsonObject { ["type"] = "null" }),
    };
}
