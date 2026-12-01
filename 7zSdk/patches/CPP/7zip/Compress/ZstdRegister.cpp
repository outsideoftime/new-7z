// ZstdRegister.cpp
// New7z engine patch: expose the built-in Zstandard decoder under the method id
// used by 7-Zip Zstandard Edition inside 7z containers (0x4F71101).
// Decoder only: New7z reads zstd-compressed 7z archives but never creates them.

#include "StdAfx.h"

#include "../Common/RegisterCodec.h"

#include "ZstdDecoder.h"

static void *CreateZstdDecoder()
{
  return (void *)(ICompressCoder *)(new NCompress::NZstd::CDecoder);
}

static const CCodecInfo g_CodecsInfo[] =
{
  { CreateZstdDecoder, NULL, (CMethodId)0x4F71101, "ZSTD", 1, false }
};

REGISTER_CODECS(Zstd)
