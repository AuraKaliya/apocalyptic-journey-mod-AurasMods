using System;
using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>CIL integer stack semantics. Host parsing/culture and gameplay effects are separate bindings.</summary>
public static class CilScalar
{
    public static StateValue Evaluate(string operation, IReadOnlyList<StateValue> values)
    {
        // Native Mono keeps F-stack intermediates at double precision. Float64 cells carry their exact IEEE bits;
        // method arguments, fields and locals narrow explicitly to the declared Single storage type.
        if(operation.StartsWith("f4.",StringComparison.Ordinal) || operation.StartsWith("f8.",StringComparison.Ordinal))
        {
            double Number(StateValue value)=>value.Kind==StateValueKind.Float32?value.AsFloat32():value.AsFloat64();
            StateValue Packed(double value)=>StateValue.Float64(value);var op=operation.Substring(3);
            if(op=="from-i4")return operation.StartsWith("f8.",StringComparison.Ordinal)?StateValue.Float64(values[0].AsInt32()):StateValue.Float32((float)values[0].AsInt32());var x=Number(values[0]);
            if(op=="store")return operation.StartsWith("f8.",StringComparison.Ordinal)?StateValue.Float64(x):StateValue.Float32((float)x);if(op=="to-i4")return StateValue.Int32(NativeCombatNumbers.UncheckedInt(x));if(op=="neg")return Packed(-x);
            var y=Number(values[1]);if(op=="add")return Packed(x+y);if(op=="sub")return Packed(x-y);if(op=="mul")return Packed(x*y);if(op=="div")return Packed(x/y);if(op=="rem")return Packed(x%y);
            var unordered=double.IsNaN(x)||double.IsNaN(y);return StateValue.Int32((op switch {"ceq" or "beq"=>x==y,"bne.un"=>x!=y,"clt" or "blt"=>x<y,"cgt" or "bgt"=>x>y,"bge"=>x>=y,"ble"=>x<=y,"clt.un" or "blt.un"=>unordered||x<y,"cgt.un" or "bgt.un"=>unordered||x>y,"bge.un"=>unordered||x>=y,"ble.un"=>unordered||x<=y,_=>throw new NotSupportedException("Unbound F-stack operation.")})?1:0);
        }
        var unary = operation == "truth" || operation == "not-truth" || operation == "to-i4" || operation == "check-ref" || operation == "i4.neg" || operation == "i4.not";
        if (values.Count != (unary ? 1 : 2)) throw new ArgumentException("Invalid scalar arity.");
        StateValue Bit(bool value) => StateValue.Int32(value ? 1 : 0);
        if (operation == "check-ref")
        {
            if (values[0].Kind == StateValueKind.EntityReference && values[0].AsReference() == 0) throw new NullReferenceException();
            if (values[0].Kind != StateValueKind.EntityReference && values[0].Kind != StateValueKind.Text) throw new InvalidOperationException("Unbound CLR receiver representation.");
            return values[0];
        }
        if (operation == "truth" || operation == "not-truth")
        {
            var value = values[0];
            var truth = value.Kind == StateValueKind.Int32 ? value.AsInt32() != 0 : value.Kind == StateValueKind.EntityReference ? value.AsReference() != 0
                : value.Kind == StateValueKind.Boolean ? value.AsBoolean() : value.Kind == StateValueKind.Text ? true : throw new InvalidOperationException("CIL truth requires an integer or reference.");
            return StateValue.Boolean(operation == "truth" ? truth : !truth);
        }
        if (operation == "to-i4") return values[0].Kind == StateValueKind.Boolean ? Bit(values[0].AsBoolean()) : StateValue.Int32(values[0].AsInt32());
        if (operation == "ref.eq")
        {
            if (values[0].Kind == StateValueKind.Text || values[1].Kind == StateValueKind.Text)
            {
                var other = values[0].Kind == StateValueKind.Text ? values[1] : values[0];
                if (other.Kind != StateValueKind.EntityReference || other.AsReference() != 0) throw new NotSupportedException("String reference identity is not a value comparison.");
                return Bit(false);
            }
            return Bit(values[0].AsReference() == values[1].AsReference());
        }
        var a = values[0].AsInt32(); var b = unary ? 0 : values[1].AsInt32();
        return operation switch {
            "i4.add" => StateValue.Int32(unchecked(a + b)), "i4.sub" => StateValue.Int32(unchecked(a - b)),
            "i4.mul" => StateValue.Int32(unchecked(a * b)), "i4.div" => StateValue.Int32(a / b), "i4.rem" => StateValue.Int32(a % b),
            "i4.div.un" => StateValue.Int32(unchecked((int)((uint)a / (uint)b))), "i4.rem.un" => StateValue.Int32(unchecked((int)((uint)a % (uint)b))),
            "i4.and" => StateValue.Int32(a & b), "i4.or" => StateValue.Int32(a | b), "i4.xor" => StateValue.Int32(a ^ b),
            "i4.shl" => StateValue.Int32(a << b), "i4.shr" => StateValue.Int32(a >> b), "i4.shr.un" => StateValue.Int32(unchecked((int)((uint)a >> b))),
            "i4.neg" => StateValue.Int32(unchecked(-a)), "i4.not" => StateValue.Int32(~a),
            "i4.eq" => Bit(a == b), "i4.lt" => Bit(a < b), "i4.gt" => Bit(a > b),
            "i4.lt.un" => Bit((uint)a < (uint)b), "i4.gt.un" => Bit((uint)a > (uint)b),
            _ => throw new NotSupportedException("Unbound scalar operation: " + operation)
        };
    }
}
