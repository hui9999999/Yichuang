#!/usr/bin/env python3
"""Pure-stdlib ONNX Protobuf weight quantizer (int8 per-channel or fp16).

Rewrites large 2D+ FLOAT initializers in GraphProto without changing opset_import
or any metadata_props (such as PaddleOCR's `character` dictionary).
"""
import argparse
import hashlib
import math
import struct
import sys


# ---------- Minimal Protobuf wire-format helpers ----------

def read_varint(buf, pos):
    val = 0
    shift = 0
    while True:
        b = buf[pos]
        pos += 1
        val |= (b & 0x7F) << shift
        if not (b & 0x80):
            return val, pos
        shift += 7


def encode_varint(val):
    if val < 0:
        val &= (1 << 64) - 1
    out = bytearray()
    while True:
        b = val & 0x7F
        val >>= 7
        if val:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)


def encode_tag(field_num, wire_type):
    return encode_varint((field_num << 3) | wire_type)


def encode_bytes_field(field_num, data):
    return encode_tag(field_num, 2) + encode_varint(len(data)) + data


def encode_string_field(field_num, s):
    return encode_bytes_field(field_num, s.encode("utf-8"))


def encode_int_field(field_num, v):
    return encode_tag(field_num, 0) + encode_varint(v)


def iter_raw_fields(buf, start=0, end=None):
    """Yield (field_num, wire_type, payload_bytes, full_slice_bytes)."""
    if end is None:
        end = len(buf)
    pos = start
    while pos < end:
        fstart = pos
        tag, pos = read_varint(buf, pos)
        fn, wt = tag >> 3, tag & 7
        if wt == 0:
            v, pos = read_varint(buf, pos)
            yield fn, wt, v, buf[fstart:pos]
        elif wt == 1:
            p = buf[pos:pos + 8]
            pos += 8
            yield fn, wt, p, buf[fstart:pos]
        elif wt == 2:
            ln, pos = read_varint(buf, pos)
            p = buf[pos:pos + ln]
            pos += ln
            yield fn, wt, p, buf[fstart:pos]
        elif wt == 5:
            p = buf[pos:pos + 4]
            pos += 4
            yield fn, wt, p, buf[fstart:pos]
        else:
            raise ValueError(f"Unsupported protobuf wire type: {wt} at offset {fstart}")


# ---------- ONNX message builders ----------

def build_tensor_proto(name, dims, data_type, raw_data):
    parts = bytearray()
    for d in dims:
        parts += encode_int_field(1, d)  # dims
    parts += encode_int_field(2, data_type)  # data_type
    parts += encode_string_field(8, name)  # name
    parts += encode_bytes_field(9, raw_data)  # raw_data
    return bytes(parts)


def build_attr_int(name, value):
    # AttributeProto: name=1, i=3, type=20 (INT=2)
    return (
        encode_string_field(1, name)
        + encode_int_field(3, value)
        + encode_int_field(20, 2)
    )


def build_node_proto(op_type, inputs, outputs, name, attrs=None):
    parts = bytearray()
    for inp in inputs:
        parts += encode_string_field(1, inp)
    for out in outputs:
        parts += encode_string_field(2, out)
    parts += encode_string_field(3, name)
    parts += encode_string_field(4, op_type)
    if attrs:
        for attr in attrs:
            parts += encode_bytes_field(5, attr)
    return bytes(parts)


# ---------- TensorProto parsing & quantization ----------

def parse_initializer(raw_tp):
    dims = []
    data_type = 0
    name = ""
    raw_data = None
    float_chunks = []
    has_other_data = False

    for fn, wt, val, _ in iter_raw_fields(raw_tp):
        if fn == 1:  # dims (repeated int64, packed or unpacked)
            if wt == 0:
                dims.append(val)
            elif wt == 2:
                p = 0
                while p < len(val):
                    d, p = read_varint(val, p)
                    dims.append(d)
        elif fn == 2 and wt == 0:  # data_type
            data_type = val
        elif fn == 4:  # float_data (repeated float, packed or unpacked)
            float_chunks.append(val)
        elif fn == 8 and wt == 2:  # name
            name = val.decode("utf-8")
        elif fn == 9 and wt == 2:  # raw_data
            raw_data = val
        elif fn == 13 and wt == 2:  # external_data
            has_other_data = True

    if has_other_data or data_type != 1 or len(dims) < 2 or not name:
        return None

    total = 1
    for d in dims:
        total *= d
    if total < 1024:
        return None

    if raw_data is not None:
        if len(raw_data) != total * 4:
            return None
        float_bytes = raw_data
    elif float_chunks:
        float_bytes = b"".join(float_chunks)
        if len(float_bytes) != total * 4:
            return None
    else:
        return None

    return name, dims, float_bytes


def quantize_int8_per_channel(dims, float_bytes):
    n_ch = dims[0]
    total = len(float_bytes) // 4
    ch_size = total // n_ch
    floats = struct.unpack(f"<{total}f", float_bytes)

    q_out = bytearray(total)
    scales = []
    for c in range(n_ch):
        base = c * ch_size
        row = floats[base:base + ch_size]
        max_abs = 0.0
        for v in row:
            av = abs(v)
            if av > max_abs:
                max_abs = av
        if max_abs == 0.0 or not math.isfinite(max_abs):
            scale = 1.0
            inv = 0.0
        else:
            scale = max_abs / 127.0
            inv = 1.0 / scale
        scales.append(scale)
        for j, v in enumerate(row):
            if not math.isfinite(v):
                qv = 0
            else:
                qv = int(round(v * inv))
                if qv > 127:
                    qv = 127
                elif qv < -127:
                    qv = -127
            q_out[base + j] = qv & 0xFF

    scale_dims = [n_ch] + [1] * (len(dims) - 1)
    scale_bytes = struct.pack(f"<{n_ch}f", *scales)
    return bytes(q_out), scale_dims, scale_bytes


def quantize_fp16(float_bytes):
    total = len(float_bytes) // 4
    floats = struct.unpack(f"<{total}f", float_bytes)
    out = bytearray(total * 2)
    pack_into = struct.pack_into
    for i, v in enumerate(floats):
        if math.isnan(v):
            v = 0.0
        elif v > 65504.0:
            v = 65504.0
        elif v < -65504.0:
            v = -65504.0
        pack_into("<e", out, i * 2, v)
    return bytes(out)


def get_value_info_name(raw_vi):
    for fn, wt, val, _ in iter_raw_fields(raw_vi):
        if fn == 1 and wt == 2:
            return val.decode("utf-8", "replace")
    return ""


def process_graph(raw_graph, mode):
    nodes = []
    initializers = []
    inputs = []
    others = []

    for fn, wt, val, full in iter_raw_fields(raw_graph):
        if fn == 1 and wt == 2:  # node
            nodes.append(full)
        elif fn == 5 and wt == 2:  # initializer
            initializers.append((val, full))
        elif fn == 11 and wt == 2:  # input
            inputs.append((val, full))
        else:
            others.append(full)

    prepend_nodes = []
    new_inits = []
    quantized_names = set()
    q_count = 0
    saved_bytes = 0

    for val, full in initializers:
        parsed = parse_initializer(val)
        if parsed is None:
            new_inits.append(full)
            continue
        name, dims, float_bytes = parsed
        quantized_names.add(name)
        q_count += 1

        if mode == "int8":
            q_bytes, scale_dims, scale_bytes = quantize_int8_per_channel(dims, float_bytes)
            q_name = f"{name}__q8"
            s_name = f"{name}__scale"
            f_name = f"{name}__f32"
            new_inits.append(encode_bytes_field(5, build_tensor_proto(q_name, dims, 3, q_bytes)))
            new_inits.append(encode_bytes_field(5, build_tensor_proto(s_name, scale_dims, 1, scale_bytes)))
            prepend_nodes.append(encode_bytes_field(1, build_node_proto(
                "Cast", [q_name], [f_name], f"__qcast_{q_count}", [build_attr_int("to", 1)]
            )))
            prepend_nodes.append(encode_bytes_field(1, build_node_proto(
                "Mul", [f_name, s_name], [name], f"__qmul_{q_count}"
            )))
            saved_bytes += len(float_bytes) - len(q_bytes) - len(scale_bytes)
        elif mode == "fp16":
            h_bytes = quantize_fp16(float_bytes)
            h_name = f"{name}__f16"
            new_inits.append(encode_bytes_field(5, build_tensor_proto(h_name, dims, 10, h_bytes)))
            prepend_nodes.append(encode_bytes_field(1, build_node_proto(
                "Cast", [h_name], [name], f"__hcast_{q_count}", [build_attr_int("to", 1)]
            )))
            saved_bytes += len(float_bytes) - len(h_bytes)
        else:
            raise ValueError(f"Unknown mode: {mode}")

    kept_inputs = []
    for val, full in inputs:
        if get_value_info_name(val) in quantized_names:
            continue
        kept_inputs.append(full)

    out = bytearray()
    for n in prepend_nodes:
        out += n
    for n in nodes:
        out += n
    for ini in new_inits:
        out += ini
    for inp in kept_inputs:
        out += inp
    for other in others:
        out += other
    return bytes(out), q_count, saved_bytes


def quantize_model(src_path, dst_path, mode):
    buf = open(src_path, "rb").read()
    out = bytearray()
    q_count = 0
    saved_bytes = 0
    for fn, wt, val, full in iter_raw_fields(buf):
        if fn == 7 and wt == 2:  # graph
            new_graph, q_count, saved_bytes = process_graph(val, mode)
            out += encode_bytes_field(7, new_graph)
        else:
            out += full
    out_bytes = bytes(out)
    with open(dst_path, "wb") as f:
        f.write(out_bytes)
    sha = hashlib.sha256(out_bytes).hexdigest()
    pct = 100.0 * (len(buf) - len(out_bytes)) / max(1, len(buf))
    print(f"[{mode}] {src_path} -> {dst_path}")
    print(f"  quantized={q_count} tensors, {len(buf):,} -> {len(out_bytes):,} bytes (-{pct:.1f}%)")
    print(f"  sha256={sha}")
    return sha


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("input")
    ap.add_argument("output")
    ap.add_argument("--mode", choices=["int8", "fp16"], default="int8")
    args = ap.parse_args()
    quantize_model(args.input, args.output, args.mode)


if __name__ == "__main__":
    main()
