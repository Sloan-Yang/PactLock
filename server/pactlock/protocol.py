"""Public wire data only. The mailbox has no endpoint for keys or plaintext."""
import base64
import binascii
import hashlib
import re
from typing import Annotated

from cryptography.exceptions import InvalidSignature
from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.hazmat.primitives.asymmetric.utils import encode_dss_signature
from fastapi import HTTPException
from pydantic import BaseModel, ConfigDict, Field

Blob = Annotated[str, Field(pattern=r"^[a-zA-Z0-9_-]+$")]
Identifier = Annotated[str, Field(pattern=r"^[a-f0-9]{32}$")]
HexDigest = Annotated[str, Field(pattern=r"^[a-f0-9]{64}$")]
Proof = Annotated[str, Field(pattern=r"^[a-zA-Z0-9_-]{86}$")]
Point = Annotated[str, Field(pattern=r"^[a-zA-Z0-9_-]{87}$")]


class Model(BaseModel):
    model_config = ConfigDict(strict=True, extra="forbid")


class Register(Model):
    signing: Point
    agreement: Point


class Invitation(Model):
    digest: HexDigest


class Binding(Model):
    link: Identifier


class Confirm(Binding):
    proof: Proof


class Envelope(Binding):
    id: Identifier
    to: HexDigest
    ephemeral: Point
    iv: Annotated[str, Field(pattern=r"^[a-zA-Z0-9_-]{16}$")]
    expires: int
    box: Annotated[Blob, Field(min_length=44, max_length=8192)]
    signature: Proof


class Sync(Model):
    ack: list[Identifier] = Field(default_factory=list, max_length=64)


def digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def lines(*fields: object) -> bytes:
    return "\n".join(str(field) for field in fields).encode("ascii")


def device_id(signing: str, agreement: str) -> str:
    return digest(lines("PactLock/v2/device", signing, agreement))


def b64(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode("ascii")


def decode(text: str, size: int | None = None) -> bytes:
    try:
        result = base64.b64decode(text + "=" * (-len(text) % 4), b"-_", validate=True)
    except (ValueError, binascii.Error):
        raise HTTPException(400, "invalid_encoding") from None
    if (size is not None and len(result) != size) or b64(result) != text:
        raise HTTPException(400, "invalid_encoding")
    return result


def check_point(point: str) -> ec.EllipticCurvePublicKey:
    raw = decode(point, 65)
    try:
        if raw[0] != 4:
            raise ValueError()
        return ec.EllipticCurvePublicKey.from_encoded_point(ec.SECP256R1(), raw)
    except ValueError:
        raise HTTPException(400, "invalid_public_key") from None


def verify(key: str, message: bytes, proof: str) -> None:
    raw = decode(proof, 64)
    sig = encode_dss_signature(int.from_bytes(raw[:32], "big"), int.from_bytes(raw[32:], "big"))
    try:
        check_point(key).verify(sig, message, ec.ECDSA(hashes.SHA256()))
    except (InvalidSignature, ValueError):
        raise HTTPException(401, "invalid_signature") from None


def http_text(path: str, device: str, issued: str, nonce: str, body: bytes) -> bytes:
    return lines("PactLock/v2/http", "POST", path, device, issued, nonce, digest(body))


def confirmation(link: dict, device: str) -> bytes:
    return lines("PactLock/v2/bind", link["id"], link["owner"], link["guest"], link["invitation"], device)


def envelope_text(packet: Envelope, sender: str) -> bytes:
    return lines("PactLock/v2/seal", packet.link, packet.id, sender, packet.to,
                 packet.ephemeral, packet.iv, packet.expires, packet.box)


def validate_headers(headers, now: int) -> tuple[str, str, str, str]:
    names = ["x-pact-device", "x-pact-time", "x-pact-nonce", "x-pact-signature"]
    if any(len(headers.getlist(name)) != 1 for name in names):
        raise HTTPException(401, "authentication_required")
    device, issued, nonce, proof = (headers[name] for name in names)
    if not (re.fullmatch("[0-9a-f]{64}", device) and re.fullmatch("[0-9]{10}", issued)
            and re.fullmatch("[A-Za-z0-9_-]{22}", nonce) and re.fullmatch("[A-Za-z0-9_-]{86}", proof)):
        raise HTTPException(401, "invalid_headers")
    if abs(now - int(issued)) > 120:
        raise HTTPException(401, "clock_skew")
    decode(nonce, 16)
    return device, issued, nonce, proof
