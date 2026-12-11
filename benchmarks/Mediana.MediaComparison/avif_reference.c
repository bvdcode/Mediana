// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

#include <avif/avif.h>
#include <stdio.h>
#include <string.h>

static int report_error(avifResult result, const avifDecoder* decoder)
{
    if (result == AVIF_RESULT_OK) { return 1; }
    fprintf(stderr, "%s: %s\n", avifResultToString(result), decoder->diag.error);
    return 0;
}

int main(int argc, char** argv)
{
    if (argc != 4 && (argc != 5 || strcmp(argv[4], "scalar-color") != 0)) {
        fprintf(stderr, "Usage: avif-reference input.avif output.rgba nearest|bilinear [scalar-color]\n");
        return 1;
    }
    avifChromaUpsampling filter;
    if (strcmp(argv[3], "nearest") == 0) {
        filter = AVIF_CHROMA_UPSAMPLING_NEAREST;
    } else if (strcmp(argv[3], "bilinear") == 0) {
        filter = AVIF_CHROMA_UPSAMPLING_BILINEAR;
    } else {
        fprintf(stderr, "Supported chroma filters: nearest, bilinear.\n");
        return 1;
    }

    int status = 1;
    avifDecoder* decoder = avifDecoderCreate();
    avifImage* image = avifImageCreateEmpty();
    avifRGBImage rgb = {0};
    FILE* output = NULL;
    if (decoder == NULL || image == NULL) { goto cleanup; }
    decoder->maxThreads = 2;
    decoder->codecChoice = AVIF_CODEC_CHOICE_DAV1D;
    if (!report_error(avifDecoderReadFile(decoder, image, argv[1]), decoder)) { goto cleanup; }
    avifRGBImageSetDefaults(&rgb, image);
    rgb.depth = 8;
    rgb.format = AVIF_RGB_FORMAT_RGBA;
    rgb.chromaUpsampling = filter;
    rgb.avoidLibYUV = argc == 5;
    if (!report_error(avifRGBImageAllocatePixels(&rgb), decoder) ||
        !report_error(avifImageYUVToRGB(image, &rgb), decoder)) { goto cleanup; }

    output = fopen(argv[2], "wbx");
    if (output == NULL) { goto cleanup; }
    for (uint32_t row = 0; row < rgb.height; row++) {
        if (fwrite(rgb.pixels + (size_t)row * rgb.rowBytes, 4, rgb.width, output) != rgb.width) { goto cleanup; }
    }
    status = fclose(output) == 0 ? 0 : 1;
    output = NULL;
    printf("%ux%u; source-color RGBA8; chroma %s; libavif %s\n", rgb.width, rgb.height, argv[3], avifVersion());

cleanup:
    if (output != NULL) { fclose(output); }
    avifRGBImageFreePixels(&rgb);
    if (image != NULL) { avifImageDestroy(image); }
    if (decoder != NULL) { avifDecoderDestroy(decoder); }
    return status;
}
