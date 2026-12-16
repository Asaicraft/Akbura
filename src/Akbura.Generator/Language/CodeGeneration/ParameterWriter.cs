using Akbura.Language.Symbols;
using System.Diagnostics;

namespace Akbura.Language.CodeGeneration;

internal readonly ref partial struct ParameterWriter
{
    private readonly CodeWriter _writer;
    private readonly CSharpValueWriter _valueWriter;
    private readonly CSharpSyntaxWriter _syntaxWriter;
    private readonly SourceMappingWriter _mappings;
    private readonly string _ownerTypeName;

    public ParameterWriter(
        CodeWriter writer,
        ComponentGenerationSourceMap sourceMap,
        string ownerTypeName)
    {
        Debug.Assert(writer != null);
        Debug.Assert(sourceMap != null);
        Debug.Assert(!string.IsNullOrEmpty(ownerTypeName));

        _writer = writer!;
        _valueWriter = new CSharpValueWriter(writer!);
        _syntaxWriter = new CSharpSyntaxWriter(writer!);
        _mappings = new SourceMappingWriter(writer!, sourceMap!);
        _ownerTypeName = ownerTypeName;
    }

    public void Write(in ComponentParameterPlan plan)
    {
        if (plan.Kind == ComponentParameterKind.Dictionary)
        {
            WriteDictionary(plan);
            return;
        }

        if (plan.Kind == ComponentParameterKind.Collection)
        {
            WriteCollection(plan);
            return;
        }

        WriteValue(plan);
    }

    public void WriteHotReloadAssignment(
        in ComponentParameterPlan plan,
        string previousManifestExpression)
    {
        Debug.Assert(!string.IsNullOrEmpty(previousManifestExpression));

        WriteDescriptorName(plan.Name);
        _writer.WriteLine(" =");
        _writer.CurrentIndent += _writer.TabSize;
        GeneratedMemberNameWriter.WriteParameterFactory(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine("(");
        _writer.CurrentIndent += _writer.TabSize;
        WriteHotReloadPropertyLookup(
            plan,
            previousManifestExpression,
            sourceProperty: false);
        if (plan.Kind == ComponentParameterKind.Collection && plan.Collection.ObservesChanges)
        {
            _writer.WriteLine(",");
            WriteHotReloadPropertyLookup(
                plan,
                previousManifestExpression,
                sourceProperty: true);
        }
        _writer.WriteLine(");");
        _writer.CurrentIndent -= _writer.TabSize * 2;
    }

    private void WriteHotReloadPropertyLookup(
        in ComponentParameterPlan plan,
        string previousManifestExpression,
        bool sourceProperty)
    {
        _writer.WriteLine(
            "global::Akbura.HotReload.AkburaHotReloadRuntime.FindProperty<");
        _writer.CurrentIndent += _writer.TabSize;
        if (sourceProperty)
        {
            _writer.Write("global::Avalonia.DirectProperty<");
            _writer.Write(_ownerTypeName);
            _writer.WriteLine(", object?>>");
        }
        else
        {
            WriteHotReloadPropertyType(plan);
            _writer.WriteLine(">");
        }
        _writer.WriteLine("(");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.Write(previousManifestExpression);
        _writer.WriteLine(",");
        _writer.WriteStringLiteral(sourceProperty
            ? plan.HotReloadKey + ":source"
            : plan.HotReloadKey);
        _writer.Write(")");
        _writer.CurrentIndent -= _writer.TabSize * 2;
    }

    private void WriteValue(in ComponentParameterPlan plan)
    {
        WriteValueDescriptor(plan);
        _writer.WriteLine();
        WriteValueDescriptorFactory(plan);
        _writer.WriteLine();

        if (plan.IsContent)
        {
            _writer.WriteLine("[global::Avalonia.Metadata.Content]");
        }

        WriteValueProperty(plan);

        if (plan.IsContent)
        {
            _writer.WriteLine();
            WriteSingleContentChangedHandler();
        }
    }

    private void WriteValueDescriptor(in ComponentParameterPlan plan)
    {
        _writer.WriteLine("#if DEBUG");
        _writer.Write("public static global::Akbura.ComponentTree.Parameter<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteParameterType(plan);
        _writer.Write("> ");
        WriteDescriptorName(plan.Name);
        _writer.WriteLine(" =");
        _writer.WriteLine("#else");
        _writer.Write("public static readonly global::Akbura.ComponentTree.Parameter<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteParameterType(plan);
        _writer.Write("> ");
        WriteDescriptorName(plan.Name);
        _writer.WriteLine(" =");
        _writer.WriteLine("#endif");
        _writer.CurrentIndent += _writer.TabSize;
        GeneratedMemberNameWriter.WriteParameterFactory(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine("(null);");
        _writer.CurrentIndent -= _writer.TabSize;
    }

    private void WriteValueDescriptorFactory(in ComponentParameterPlan plan)
    {
        _writer.WriteHiddenApiAttributes();
        _writer.Write("private static global::Akbura.ComponentTree.Parameter<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteParameterType(plan);
        _writer.Write("> ");
        GeneratedMemberNameWriter.WriteParameterFactory(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine("(");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.Write("global::Avalonia.StyledProperty<");
        WriteParameterType(plan);
        _writer.WriteLine(">? __previous)");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        WriteOptionalValueLocal(plan);
        _writer.WriteLine("#if DEBUG");
        WriteValueDescriptorFactoryReturn(plan, recreate: true);
        _writer.WriteLine("#else");
        WriteValueDescriptorFactoryReturn(plan, recreate: false);
        _writer.WriteLine("#endif");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteValueDescriptorFactoryReturn(
        in ComponentParameterPlan plan,
        bool recreate)
    {
        _writer.Write("return global::Akbura.ComponentTree.Parameter.");
        _writer.Write(recreate ? "RecreateForHotReload" : "Create");
        _writer.Write("<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteParameterType(plan);
        _writer.WriteLine(">(");
        _writer.CurrentIndent += _writer.TabSize;

        if (recreate)
        {
            _writer.WriteLine("__previous,");
        }

        _writer.WriteStringLiteral(plan.Name);
        _writer.WriteLine(",");
        _writer.WriteLine("__defaultValue,");
        WriteBinding(plan.BindingKind);

        if (plan.IsContent)
        {
            _writer.WriteLine(",");
            _writer.WriteLine("changed: static (__owner, __change) =>");
            _writer.CurrentIndent += _writer.TabSize;
            _writer.WriteLine("__owner.__OnContentChanged(__change));");
            _writer.CurrentIndent -= _writer.TabSize;
        }
        else
        {
            _writer.WriteLine(");");
        }

        _writer.CurrentIndent -= _writer.TabSize;
    }

    private void WriteOptionalValueLocal(in ComponentParameterPlan plan)
    {
        _writer.Write("global::Avalonia.Data.Optional<");
        WriteParameterType(plan);
        _writer.Write("> __defaultValue = ");

        if (!plan.HasDefaultValue)
        {
            _writer.WriteLine("default;");
            return;
        }

        _writer.Write("new global::Avalonia.Data.Optional<");
        WriteParameterType(plan);
        _writer.WriteLine(">(");
        _writer.CurrentIndent += _writer.TabSize;

        var sourceSyntax = plan.Syntax.DefaultValue;
        Debug.Assert(sourceSyntax != null);

        if (plan.DefaultValue != null && sourceSyntax != null)
        {
            using var mapping = _mappings.WriteStart(
                sourceSyntax,
                plan.DefaultValue.Span);

            _syntaxWriter.WriteExpression(plan.DefaultValue);
        }
        else
        {
            _writer.Write("default!");
        }

        _writer.WriteLine();
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine(");");
    }

    private void WriteBinding(ParamBindingKind bindingKind)
    {
        _writer.Write("global::Akbura.ComponentTree.ParameterBinding.");
        _writer.Write(bindingKind switch
        {
            ParamBindingKind.Bind => "Bind",
            ParamBindingKind.Out => "Out",
            _ => "In",
        });
    }

    private void WriteValueProperty(in ComponentParameterPlan plan)
    {
        _writer.Write("public ");
        WriteParameterType(plan);
        _writer.Write(" ");
        _valueWriter.WriteIdentifier(plan.Name);
        _writer.WriteLine();
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.Write("get => GetValue(");
        WriteDescriptorName(plan.Name);
        _writer.WriteLine(".AvaloniaProperty);");
        _writer.Write("set => SetValue(");
        WriteDescriptorName(plan.Name);
        _writer.WriteLine(".AvaloniaProperty, value);");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteSingleContentChangedHandler()
    {
        _writer.WriteHiddenApiAttributes();
        _writer.WriteLine(
            "private void __OnContentChanged(" +
            "global::Avalonia.AvaloniaPropertyChangedEventArgs __change)");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine(
            "if (__change.OldValue is " +
            "global::Avalonia.Controls.Control __oldContent)");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("LogicalChildren.Remove(__oldContent);");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        _writer.WriteLine();
        _writer.WriteLine(
            "if (__change.NewValue is " +
            "global::Avalonia.Controls.Control __newContent)");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("LogicalChildren.Add(__newContent);");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteCollection(in ComponentParameterPlan plan)
    {
        WriteCollectionFields(plan);
        _writer.WriteLine();
        WriteCollectionBackingGetter(plan);
        _writer.WriteLine();
        if (plan.Collection.ObservesChanges)
        {
            WriteCollectionBindingMembers(plan);
            _writer.WriteLine();
        }

        if (plan.IsContent)
        {
            WriteCollectionLogicalChildrenGetter(plan);
            _writer.WriteLine();
        }

        WriteCollectionDescriptor(plan);
        _writer.WriteLine();
        WriteCollectionDescriptorFactory(plan);
        _writer.WriteLine();
        WriteCollectionGetter(plan);
        _writer.WriteLine();

        if (plan.IsContent)
        {
            _writer.WriteLine("[global::Avalonia.Metadata.Content]");
        }

        WriteCollectionProperty(plan);
        _writer.WriteLine();
        WriteCollectionAddMethod(plan);

        if (!plan.IsContent)
        {
            return;
        }

        if (plan.Collection.ObservesChanges)
        {
            _writer.WriteLine();
            WriteCollectionChangedHandler(plan);
        }

        _writer.WriteLine();
        WriteLogicalChildrenSynchronizer(plan);
    }

    private void WriteCollectionFields(in ComponentParameterPlan plan)
    {
        _writer.WriteLine("#if DEBUG");
        _writer.Write("private ");
        _valueWriter.WriteTypeNameWithNullableAnnotation(plan.Collection.BackingType);
        _writer.Write("? ");
        GeneratedMemberNameWriter.WriteCollectionField(_writer, plan.GeneratedName);
        _writer.WriteLine(";");
        _writer.WriteLine("#else");
        _writer.Write("private readonly ");
        _valueWriter.WriteTypeNameWithNullableAnnotation(plan.Collection.BackingType);
        _writer.Write(" ");
        GeneratedMemberNameWriter.WriteCollectionField(_writer, plan.GeneratedName);
        _writer.WriteLine(" = [];");
        _writer.WriteLine("#endif");

        if (plan.IsContent && plan.Collection.ObservesChanges)
        {
            _writer.Write("private bool ");
            GeneratedMemberNameWriter.WriteCollectionSubscribedField(_writer, plan.GeneratedName);
            _writer.WriteLine(";");
        }

        if (plan.IsContent)
        {
            _writer.WriteLine("#if DEBUG");
            _writer.Write(
                "private global::System.Collections.Generic.List<" +
                "global::Avalonia.Controls.Control>? ");
            GeneratedMemberNameWriter.WriteCollectionLogicalChildrenField(
                _writer,
                plan.GeneratedName);
            _writer.WriteLine(";");
            _writer.WriteLine("#else");
            _writer.Write(
                "private readonly global::System.Collections.Generic.List<" +
                "global::Avalonia.Controls.Control> ");
            GeneratedMemberNameWriter.WriteCollectionLogicalChildrenField(
                _writer,
                plan.GeneratedName);
            _writer.WriteLine(" = [];");
            _writer.WriteLine("#endif");
        }
    }

    private void WriteCollectionBackingGetter(in ComponentParameterPlan plan)
    {
        _writer.WriteHiddenApiAttributes();
        _writer.Write("private ");
        _valueWriter.WriteTypeNameWithNullableAnnotation(plan.Collection.BackingType);
        _writer.Write(" ");
        GeneratedMemberNameWriter.WriteCollectionBackingGetter(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine("()");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("#if DEBUG");
        _writer.Write("return ");
        GeneratedMemberNameWriter.WriteCollectionField(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine(" ??= [];");
        _writer.WriteLine("#else");
        _writer.Write("return ");
        GeneratedMemberNameWriter.WriteCollectionField(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine(";");
        _writer.WriteLine("#endif");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteCollectionLogicalChildrenGetter(
        in ComponentParameterPlan plan)
    {
        _writer.WriteHiddenApiAttributes();
        _writer.WriteLine(
            "private global::System.Collections.Generic.List<" +
            "global::Avalonia.Controls.Control>");
        _writer.CurrentIndent += _writer.TabSize;
        GeneratedMemberNameWriter.WriteCollectionLogicalChildrenGetter(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine("()");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("#if DEBUG");
        _writer.Write("return ");
        GeneratedMemberNameWriter.WriteCollectionLogicalChildrenField(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine(" ??= [];");
        _writer.WriteLine("#else");
        _writer.Write("return ");
        GeneratedMemberNameWriter.WriteCollectionLogicalChildrenField(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine(";");
        _writer.WriteLine("#endif");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteCollectionDescriptor(in ComponentParameterPlan plan)
    {
        _writer.WriteLine("#if DEBUG");
        _writer.Write(plan.Collection.ObservesChanges
            ? "public static global::Akbura.ComponentTree.CollectionParameter<"
            : "public static global::Akbura.ComponentTree.ReadOnlyParameter<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteCollectionPropertyType(plan);
        _writer.Write("> ");
        WriteDescriptorName(plan.Name);
        _writer.WriteLine(" =");
        _writer.WriteLine("#else");
        _writer.Write(plan.Collection.ObservesChanges
            ? "public static readonly global::Akbura.ComponentTree.CollectionParameter<"
            : "public static readonly global::Akbura.ComponentTree.ReadOnlyParameter<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteCollectionPropertyType(plan);
        _writer.Write("> ");
        WriteDescriptorName(plan.Name);
        _writer.WriteLine(" =");
        _writer.WriteLine("#endif");
        _writer.CurrentIndent += _writer.TabSize;
        GeneratedMemberNameWriter.WriteParameterFactory(
            _writer,
            plan.GeneratedName);
        _writer.Write(plan.Collection.ObservesChanges ? "(null, null)" : "(null)");
        _writer.WriteLine(";");
        _writer.CurrentIndent -= _writer.TabSize;
    }

    private void WriteCollectionDescriptorFactory(in ComponentParameterPlan plan)
    {
        _writer.WriteHiddenApiAttributes();
        _writer.Write(plan.Collection.ObservesChanges
            ? "private static global::Akbura.ComponentTree.CollectionParameter<"
            : "private static global::Akbura.ComponentTree.ReadOnlyParameter<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteCollectionPropertyType(plan);
        _writer.Write("> ");
        GeneratedMemberNameWriter.WriteParameterFactory(
            _writer,
            plan.GeneratedName);
        _writer.WriteLine("(");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.Write("global::Avalonia.DirectProperty<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteCollectionPropertyType(plan);
        _writer.Write(">? __previous");
        if (plan.Collection.ObservesChanges)
        {
            _writer.WriteLine(",");
            _writer.Write("global::Avalonia.DirectProperty<");
            _writer.Write(_ownerTypeName);
            _writer.WriteLine(", object?>? __previousSource)");
        }
        else
        {
            _writer.WriteLine(")");
        }
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("#if DEBUG");
        WriteCollectionDescriptorFactoryReturn(plan, recreate: true);
        _writer.WriteLine("#else");
        WriteCollectionDescriptorFactoryReturn(plan, recreate: false);
        _writer.WriteLine("#endif");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteCollectionDescriptorFactoryReturn(
        in ComponentParameterPlan plan,
        bool recreate)
    {
        _writer.Write("return global::Akbura.ComponentTree.Parameter.");
        _writer.Write(plan.Collection.ObservesChanges
            ? (recreate ? "RecreateCollectionForHotReload" : "CreateCollection")
            : (recreate ? "RecreateReadOnlyForHotReload" : "CreateReadOnly"));
        _writer.Write("<");
        _writer.Write(_ownerTypeName);
        _writer.Write(", ");
        WriteCollectionPropertyType(plan);
        _writer.WriteLine(">(");
        _writer.CurrentIndent += _writer.TabSize;

        if (recreate)
        {
            _writer.WriteLine("__previous,");
            if (plan.Collection.ObservesChanges)
            {
                _writer.WriteLine("__previousSource,");
            }
        }

        _writer.WriteStringLiteral(plan.Name);
        _writer.WriteLine(",");
        GeneratedMemberNameWriter.WriteCollectionGetter(
            _writer,
            plan.GeneratedName);
        if (plan.Collection.ObservesChanges)
        {
            _writer.WriteLine(",");
            _writer.Write("static (__owner, __value) => __owner.");
            _valueWriter.WriteIdentifier(plan.Name);
            _writer.WriteLine(" = __value,");
            _writer.Write("static __owner => __owner.");
            WriteCollectionSourceGetterName(plan);
            _writer.WriteLine("(),");
            _writer.Write("static (__owner, __source) => __owner.");
            WriteCollectionSourceSetterName(plan);
            _writer.WriteLine("(__source),");
            _writer.Write("static __owner => __owner.");
            WriteCollectionSourceRefresherName(plan);
            _writer.Write("()");
        }
        _writer.WriteLine(");");
        _writer.CurrentIndent -= _writer.TabSize;
    }

    private void WriteCollectionGetter(in ComponentParameterPlan plan)
    {
        _writer.WriteHiddenApiAttributes();
        _writer.Write("private static ");
        WriteCollectionPropertyType(plan);
        _writer.Write(" ");
        GeneratedMemberNameWriter.WriteCollectionGetter(
            _writer,
            plan.GeneratedName);
        _writer.Write("(");
        _writer.Write(_ownerTypeName);
        _writer.Write(" __owner) => __owner.");
        _valueWriter.WriteIdentifier(plan.Name);
        _writer.WriteLine(";");
    }

    private void WriteCollectionProperty(in ComponentParameterPlan plan)
    {
        if (plan.Collection.ObservesChanges)
        {
            WriteObservableCollectionProperty(plan);
            return;
        }

        _writer.Write("public ");
        WriteCollectionPropertyType(plan);
        _writer.Write(" ");
        _valueWriter.WriteIdentifier(plan.Name);

        if (!plan.IsContent || !plan.Collection.ObservesChanges)
        {
            _writer.Write(" => ");
            GeneratedMemberNameWriter.WriteCollectionBackingGetter(
                _writer,
                plan.GeneratedName);
            _writer.Write("()");
            _writer.WriteLine(";");
            return;
        }

        _writer.WriteLine();
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("get");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.Write("if (!");
        GeneratedMemberNameWriter.WriteCollectionSubscribedField(_writer, plan.GeneratedName);
        _writer.WriteLine(")");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        GeneratedMemberNameWriter.WriteCollectionBackingGetter(
            _writer,
            plan.GeneratedName);
        _writer.Write("()");
        _writer.Write(".CollectionChanged += ");
        GeneratedMemberNameWriter.WriteCollectionChangedMethod(_writer, plan.GeneratedName);
        _writer.WriteLine(";");
        GeneratedMemberNameWriter.WriteCollectionSubscribedField(_writer, plan.GeneratedName);
        _writer.WriteLine(" = true;");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        _writer.WriteLine();
        _writer.Write("return ");
        GeneratedMemberNameWriter.WriteCollectionBackingGetter(
            _writer,
            plan.GeneratedName);
        _writer.Write("()");
        _writer.WriteLine(";");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteCollectionAddMethod(in ComponentParameterPlan plan)
    {
        _writer.WriteHiddenApiAttributes();
        _writer.Write("public void ");

        GeneratedMemberNameWriter.WriteCollectionAddMethod(_writer, plan.Name);

        _writer.Write("(");
        _valueWriter.WriteTypeNameWithNullableAnnotation(plan.Collection.ElementType);
        _writer.WriteLine(" __value)");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _valueWriter.WriteIdentifier(plan.Name);
        _writer.WriteLine(".Add(__value);");

        if (plan.IsContent && !plan.Collection.ObservesChanges)
        {
            GeneratedMemberNameWriter.WriteCollectionSynchronizeMethod(_writer, plan.GeneratedName);
            _writer.WriteLine("();");
        }

        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteCollectionChangedHandler(in ComponentParameterPlan plan)
    {
        _writer.WriteHiddenApiAttributes();
        _writer.Write("private void ");
        GeneratedMemberNameWriter.WriteCollectionChangedMethod(_writer, plan.GeneratedName);
        _writer.WriteLine("(");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("object? __sender,");
        _writer.WriteLine(
            "global::System.Collections.Specialized.NotifyCollectionChangedEventArgs __event)");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("switch (__event.Action)");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("case global::System.Collections.Specialized.NotifyCollectionChangedAction.Add:");
        _writer.WriteLine("case global::System.Collections.Specialized.NotifyCollectionChangedAction.Move:");
        _writer.WriteLine("case global::System.Collections.Specialized.NotifyCollectionChangedAction.Remove:");
        _writer.WriteLine("case global::System.Collections.Specialized.NotifyCollectionChangedAction.Replace:");
        _writer.CurrentIndent += _writer.TabSize;
        GeneratedMemberNameWriter.WriteCollectionSynchronizeMethod(_writer, plan.GeneratedName);
        _writer.WriteLine("();");
        _writer.WriteLine("break;");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("case global::System.Collections.Specialized.NotifyCollectionChangedAction.Reset:");
        _writer.CurrentIndent += _writer.TabSize;
        GeneratedMemberNameWriter.WriteCollectionSynchronizeMethod(_writer, plan.GeneratedName);
        _writer.WriteLine("();");
        _writer.WriteLine("break;");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("default:");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine(
            "throw new global::System.ArgumentOutOfRangeException(nameof(__event));");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteLogicalChildrenSynchronizer(in ComponentParameterPlan plan)
    {
        // Keep the derived-to-base order when a component inherits another content collection.
        _writer.WriteHiddenApiAttributes();
        _writer.WriteLine("protected override void SynchronizeContentLogicalChildrenCore()");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        GeneratedMemberNameWriter.WriteCollectionSynchronizeMethod(_writer, plan.GeneratedName);
        _writer.WriteLine("();");
        _writer.WriteLine("base.SynchronizeContentLogicalChildrenCore();");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        _writer.WriteLine();

        _writer.WriteHiddenApiAttributes();
        _writer.Write("private void ");
        GeneratedMemberNameWriter.WriteCollectionSynchronizeMethod(_writer, plan.GeneratedName);
        _writer.WriteLine("()");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.Write("foreach (var __oldContent in ");
        GeneratedMemberNameWriter.WriteCollectionLogicalChildrenGetter(
            _writer,
            plan.GeneratedName);
        _writer.Write("()");
        _writer.WriteLine(")");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("LogicalChildren.Remove(__oldContent);");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        GeneratedMemberNameWriter.WriteCollectionLogicalChildrenGetter(
            _writer,
            plan.GeneratedName);
        _writer.Write("()");
        _writer.WriteLine(".Clear();");
        _writer.Write("foreach (var __item in ");
        GeneratedMemberNameWriter.WriteCollectionBackingGetter(
            _writer,
            plan.GeneratedName);
        _writer.Write("()");
        _writer.WriteLine(")");
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine(
            "if ((object?)__item is global::Avalonia.Controls.Control __contentControl &&");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.Write("!");
        GeneratedMemberNameWriter.WriteCollectionLogicalChildrenGetter(
            _writer,
            plan.GeneratedName);
        _writer.Write("()");
        _writer.WriteLine(".Contains(__contentControl))");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("{");
        _writer.CurrentIndent += _writer.TabSize;
        _writer.WriteLine("LogicalChildren.Add(__contentControl);");
        GeneratedMemberNameWriter.WriteCollectionLogicalChildrenGetter(
            _writer,
            plan.GeneratedName);
        _writer.Write("()");
        _writer.WriteLine(".Add(__contentControl);");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
        _writer.CurrentIndent -= _writer.TabSize;
        _writer.WriteLine("}");
    }

    private void WriteParameterType(in ComponentParameterPlan plan)
    {
        _valueWriter.WriteTypeNameWithNullableAnnotation(plan.Type);
    }

    private void WriteCollectionPropertyType(in ComponentParameterPlan plan)
    {
        _valueWriter.WriteTypeNameWithNullableAnnotation(
            plan.Kind == ComponentParameterKind.Dictionary
                ? plan.Dictionary.PropertyType
                : plan.Collection.PropertyType);
    }

    private void WriteHotReloadPropertyType(in ComponentParameterPlan plan)
    {
        if (plan.Kind is ComponentParameterKind.Collection or ComponentParameterKind.Dictionary)
        {
            _writer.Write("global::Avalonia.DirectProperty<");
            _writer.Write(_ownerTypeName);
            _writer.Write(", ");
            WriteCollectionPropertyType(plan);
            _writer.Write(">");
            return;
        }

        _writer.Write("global::Avalonia.StyledProperty<");
        WriteParameterType(plan);
        _writer.Write(">");
    }

    private void WriteDescriptorName(string name)
    {
        _valueWriter.WriteIdentifier(name);
        _writer.Write("Property");
    }
}
