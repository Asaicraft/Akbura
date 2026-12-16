using Akbura.Language.Symbols;
using Microsoft.CodeAnalysis;
using System.Diagnostics;
using AkburaPropertySymbol = Akbura.Language.Symbols.IPropertySymbol;
using RoslynPropertySymbol = Microsoft.CodeAnalysis.IPropertySymbol;
using RoslynSymbol = Microsoft.CodeAnalysis.ISymbol;

namespace Akbura.Language.CodeGeneration;

internal enum PropertyWriteKind : byte
{
    None,
    ClrProperty,
    AvaloniaProperty,
    AttachedAccessor,
    ComponentParameter,
    DirectMember,
}

internal enum PropertyWriteEnd : byte
{
    None,
    Assignment,
    Invocation,
    TemplateInvocation,
}

/// <summary>
/// Contains the semantic decisions required to write one property value.
/// </summary>
internal readonly struct PropertyWritePlan
{
    private PropertyWritePlan(
        PropertyWriteKind kind,
        RoslynPropertySymbol? clrProperty,
        MarkupTargetPropertyPlan targetProperty,
        IMethodSymbol? attachedSetter,
        ITypeSymbol? receiverType,
        string? memberName,
        bool assignsCollectionSource = false)
    {
        Kind = kind;
        ClrProperty = clrProperty;
        TargetProperty = targetProperty;
        AttachedSetter = attachedSetter;
        ReceiverType = receiverType;
        MemberName = memberName;
        AssignsCollectionSource = assignsCollectionSource;
        var assignmentMember = (RoslynSymbol?)clrProperty ?? attachedSetter;
        AssignBinding = assignmentMember != null &&
            Akbura.Language.Binder.MarkupPropertyMetadataReader.HasAssignBinding(assignmentMember);
    }

    public PropertyWriteKind Kind { get; }

    public RoslynPropertySymbol? ClrProperty { get; }

    public MarkupTargetPropertyPlan TargetProperty { get; }

    public RoslynSymbol? AvaloniaProperty =>
        TargetProperty.Kind == MarkupTargetPropertyKind.StaticMember
            ? TargetProperty.Symbol
            : null;

    public IMethodSymbol? AttachedSetter { get; }

    public ITypeSymbol? ReceiverType { get; }

    public string? MemberName { get; }

    public bool IsValid => Kind != PropertyWriteKind.None;

    public bool AssignBinding { get; }

    public bool AssignsCollectionSource { get; }

    public bool HasAvaloniaPropertyTarget =>
        TargetProperty.Kind is MarkupTargetPropertyKind.StaticMember or
            MarkupTargetPropertyKind.GeneratedParameter or
            MarkupTargetPropertyKind.GeneratedCollectionParameterSource;

    public static PropertyWritePlan Create(AkburaPropertySymbol property)
    {
        return CreateCore(property, targetType: null);
    }

    public static PropertyWritePlan Create(
        AkburaPropertySymbol property,
        ITypeSymbol targetType,
        bool assignsCollectionSource = false,
        bool preferAttachedAvaloniaProperty = false)
    {
        Debug.Assert(targetType != null);

        return targetType == null
            ? default
            : CreateCore(property, targetType, assignsCollectionSource, preferAttachedAvaloniaProperty);
    }

    public static PropertyWritePlan Create(RoslynPropertySymbol property)
    {
        Debug.Assert(property != null);

        if (property is not { IsStatic: false, ContainingType: { } receiverType })
        {
            return default;
        }

        return new PropertyWritePlan(
            PropertyWriteKind.ClrProperty,
            property,
            MarkupTargetPropertyPlan.CreateClrProperty(property),
            attachedSetter: null,
            receiverType,
            memberName: null);
    }

    private static PropertyWritePlan CreateCore(
        AkburaPropertySymbol property,
        ITypeSymbol? targetType,
        bool assignsCollectionSource = false,
        bool preferAttachedAvaloniaProperty = false)
    {
        Debug.Assert(property != null);

        if (property == null)
        {
            return default;
        }

        if (preferAttachedAvaloniaProperty &&
            property.WriteKind == PropertyAccessKind.AttachedAccessor &&
            property.AvaloniaPropertyDefinition.Symbol is IFieldSymbol { IsStatic: true })
        {
            return CreateAvaloniaProperty(property);
        }

        return property.WriteKind switch
        {
            PropertyAccessKind.ClrProperty => CreateClrProperty(property),
            PropertyAccessKind.AvaloniaProperty => CreateAvaloniaProperty(property),
            PropertyAccessKind.AttachedAccessor => CreateAttachedAccessor(property),
            PropertyAccessKind.Parameter when targetType != null =>
                CreateComponentParameter(property, targetType, assignsCollectionSource),
            PropertyAccessKind.Parameter or PropertyAccessKind.Command => CreateDirectMember(property, targetType),
            _ => default,
        };
    }

    private static PropertyWritePlan CreateClrProperty(AkburaPropertySymbol property)
    {
        var clrProperty = property.WriteDefinition.Symbol as RoslynPropertySymbol ??
            property.ClrPropertyDefinition.Symbol as RoslynPropertySymbol;

        if (clrProperty is not { IsStatic: false, ContainingType: { } receiverType })
        {
            return default;
        }

        return new PropertyWritePlan(
            PropertyWriteKind.ClrProperty,
            clrProperty,
            MarkupTargetPropertyPlan.CreateClrProperty(clrProperty),
            attachedSetter: null,
            receiverType,
            memberName: null);
    }

    private static PropertyWritePlan CreateAvaloniaProperty(AkburaPropertySymbol property)
    {
        var avaloniaProperty = GetStaticMember(property.WriteDefinition.Symbol) ??
            GetStaticMember(property.AvaloniaPropertyDefinition.Symbol) ??
            GetStaticMember(property.AttachedPropertyDefinition.Symbol);

        if (avaloniaProperty?.ContainingType is not { } receiverType)
        {
            return default;
        }

        return new PropertyWritePlan(
            PropertyWriteKind.AvaloniaProperty,
            clrProperty: null,
            MarkupTargetPropertyPlan.CreateStaticMember(avaloniaProperty),
            attachedSetter: null,
            receiverType,
            memberName: null);
    }

    private static PropertyWritePlan CreateAttachedAccessor(AkburaPropertySymbol property)
    {
        var attachedSetter = property.WriteDefinition.Symbol as IMethodSymbol ??
            property.AttachedSetterDefinition.Symbol as IMethodSymbol;

        if (attachedSetter is not { IsStatic: true, Parameters.Length: > 0 })
        {
            return default;
        }

        var receiverType = property.AttachedTargetType.Symbol as ITypeSymbol ?? attachedSetter.Parameters[0].Type;

        return new PropertyWritePlan(
            PropertyWriteKind.AttachedAccessor,
            clrProperty: null,
            MarkupTargetPropertyPlan.CreateAttachedSetter(attachedSetter),
            attachedSetter,
            receiverType,
            memberName: null);
    }

    private static PropertyWritePlan CreateComponentParameter(
        AkburaPropertySymbol property,
        ITypeSymbol targetType,
        bool assignsCollectionSource)
    {
        if (string.IsNullOrEmpty(property.Name))
        {
            return default;
        }

        return new PropertyWritePlan(
            PropertyWriteKind.ComponentParameter,
            clrProperty: null,
            assignsCollectionSource
                ? MarkupTargetPropertyPlan.CreateGeneratedCollectionParameterSource(targetType, property.Name)
                : MarkupTargetPropertyPlan.CreateGeneratedParameter(targetType, property.Name),
            attachedSetter: null,
            targetType,
            property.Name,
            assignsCollectionSource);
    }

    private static PropertyWritePlan CreateDirectMember(AkburaPropertySymbol property, ITypeSymbol? targetType)
    {
        if (string.IsNullOrEmpty(property.Name))
        {
            return default;
        }

        return new PropertyWritePlan(
            PropertyWriteKind.DirectMember,
            clrProperty: null,
            targetProperty: default,
            attachedSetter: null,
            receiverType: targetType,
            property.Name);
    }

    private static RoslynSymbol? GetStaticMember(RoslynSymbol? symbol)
    {
        return symbol is IFieldSymbol { IsStatic: true } or RoslynPropertySymbol { IsStatic: true } ? symbol : null;
    }
}

/// <summary>
/// Writes the destination around a property value directly to CodeWriter.
/// </summary>
internal readonly ref struct PropertyWriter
{
    private readonly CodeWriter _writer;
    private readonly CSharpValueWriter _valueWriter;

    public PropertyWriter(CodeWriter writer)
    {
        Debug.Assert(writer != null);

        _writer = writer!;
        _valueWriter = new CSharpValueWriter(_writer);
    }

    /// <summary>
    /// Emits the property metadata used when applying or rolling back a structural update.
    /// </summary>
    public void WriteReconciliationTarget(in PropertyWritePlan plan)
    {
        if (plan.Kind == PropertyWriteKind.AvaloniaProperty)
        {
            _valueWriter.WriteStaticMemberReference(plan.AvaloniaProperty!);
            return;
        }

        // A literal owner and name let the trimmer retain just this CLR property.
        Debug.Assert(plan.ReceiverType != null);
        Debug.Assert(plan.ClrProperty != null || !string.IsNullOrEmpty(plan.MemberName));
        _writer.Write("typeof(");
        _valueWriter.WriteTypeName(plan.ReceiverType);
        _writer.Write(").GetProperty(");
        _writer.WriteStringLiteral(plan.ClrProperty?.Name ?? plan.MemberName!);
        _writer.Write(", global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.Public");
        _writer.Write(" | global::System.Reflection.BindingFlags.NonPublic");
        if (plan.Kind == PropertyWriteKind.ClrProperty)
        {
            _writer.Write(" | global::System.Reflection.BindingFlags.DeclaredOnly");
        }
        _writer.Write(")!");
    }

    public PropertyWriteEnd WriteStart(
        in PropertyWritePlan plan,
        string targetExpression, bool isControlTemplate = false)
    {
        Debug.Assert(!string.IsNullOrEmpty(targetExpression));

        if (!plan.IsValid || string.IsNullOrEmpty(targetExpression))
        {
            Debug.Fail("An invalid property write reached code generation.");
            return PropertyWriteEnd.None;
        }

        if (isControlTemplate && plan.AvaloniaProperty is IFieldSymbol field && IsStyledProperty(field.Type))
        {
            WriteAvaloniaProperty(plan, targetExpression);
            return PropertyWriteEnd.TemplateInvocation;
        }

        if (plan.AssignsCollectionSource)
        {
            return WriteCollectionSource(plan, targetExpression);
        }

        return plan.Kind switch
        {
            PropertyWriteKind.ClrProperty => WriteClrProperty(plan, targetExpression),
            PropertyWriteKind.AvaloniaProperty => WriteAvaloniaProperty(plan, targetExpression),
            PropertyWriteKind.AttachedAccessor => WriteAttachedAccessor(plan, targetExpression),
            PropertyWriteKind.ComponentParameter => WriteDirectMember(plan, targetExpression),
            PropertyWriteKind.DirectMember => WriteDirectMember(plan, targetExpression),
            _ => PropertyWriteEnd.None,
        };
    }

    public void WriteEnd(PropertyWriteEnd end)
    {
        switch (end)
        {
            case PropertyWriteEnd.Assignment:
                _writer.Write(";");
                return;

            case PropertyWriteEnd.Invocation:
                _writer.Write(");");
                return;

            case PropertyWriteEnd.TemplateInvocation:
                _writer.Write(", global::Avalonia.Data.BindingPriority.Template);");
                return;

            case PropertyWriteEnd.None:
                return;

            default:
                Debug.Fail("Unknown property-write ending.");
                return;
        }
    }

    private static bool IsStyledProperty(ITypeSymbol type)
    {
        for (var current = type as INamedTypeSymbol; current != null; current = current.BaseType)
        {
            if (current.Name == "StyledProperty" && current.ContainingNamespace.ToDisplayString() == "Avalonia")
            {
                return true;
            }
        }
        return false;
    }

    private PropertyWriteEnd WriteClrProperty(
        in PropertyWritePlan plan,
        string targetExpression)
    {
        Debug.Assert(plan.ClrProperty != null);
        Debug.Assert(plan.ReceiverType != null);

        _writer.Write("((");
        _valueWriter.WriteTypeName(plan.ReceiverType);
        _writer.Write(")").Write(targetExpression).Write(").");
        _valueWriter.WriteIdentifier(plan.ClrProperty!.Name);
        _writer.Write(" = ");

        return PropertyWriteEnd.Assignment;
    }

    private PropertyWriteEnd WriteAvaloniaProperty(
        in PropertyWritePlan plan,
        string targetExpression)
    {
        Debug.Assert(plan.AvaloniaProperty != null);

        _writer
            .Write("((global::Avalonia.AvaloniaObject)")
            .Write(targetExpression)
            .Write(").SetValue(");
        _valueWriter.WriteStaticMemberReference(plan.AvaloniaProperty!);
        _writer.Write(", ");

        return PropertyWriteEnd.Invocation;
    }

    private PropertyWriteEnd WriteAttachedAccessor(
        in PropertyWritePlan plan,
        string targetExpression)
    {
        Debug.Assert(plan.AttachedSetter != null);
        Debug.Assert(plan.AttachedSetter?.ContainingType != null);
        Debug.Assert(plan.ReceiverType != null);

        var attachedSetter = plan.AttachedSetter!;

        _valueWriter.WriteTypeName(attachedSetter.ContainingType);
        _writer.Write(".");
        _valueWriter.WriteIdentifier(attachedSetter.Name);
        _writer.Write("((");
        _valueWriter.WriteTypeName(plan.ReceiverType);
        _writer.Write(")").Write(targetExpression).Write(", ");

        return PropertyWriteEnd.Invocation;
    }

    private PropertyWriteEnd WriteDirectMember(
        in PropertyWritePlan plan,
        string targetExpression)
    {
        Debug.Assert(!string.IsNullOrEmpty(plan.MemberName));

        _writer.Write(targetExpression).Write(".");
        _valueWriter.WriteIdentifier(plan.MemberName!);
        _writer.Write(" = ");

        return PropertyWriteEnd.Assignment;
    }

    private PropertyWriteEnd WriteCollectionSource(
        in PropertyWritePlan plan,
        string targetExpression)
    {
        Debug.Assert(plan.ReceiverType != null);
        Debug.Assert(!string.IsNullOrEmpty(plan.MemberName));

        _valueWriter.WriteTypeName(plan.ReceiverType);
        _writer.Write(".");
        _valueWriter.WriteIdentifier(plan.MemberName!);
        _writer.Write("Property.SetSource((");
        _valueWriter.WriteTypeName(plan.ReceiverType);
        _writer.Write(")").Write(targetExpression).Write(", ");

        return PropertyWriteEnd.Invocation;
    }
}
