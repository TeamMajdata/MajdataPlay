#include "ffmpeg_library.h"

#include <dlfcn.h>

#include <cstdlib>
#include <string>

#include "log.h"

namespace maj_audio {
namespace {

std::string FileName(const char* library, int major) {
#if defined(__OHOS__)
    // The package holds the libraries without a version in the name, next to this one.
    static_cast<void>(major);
    return std::string("lib") + library + ".so";
#elif defined(__APPLE__)
    return std::string("lib") + library + "." + std::to_string(major) + ".dylib";
#else
    return std::string("lib") + library + ".so." + std::to_string(major);
#endif
}

std::string Path(const char* library, int major) {
    const char* directory = std::getenv("MAJ_AUDIO_FFMPEG_DIR");
    const std::string name = FileName(library, major);
    return directory && *directory ? std::string(directory) + "/" + name : name;
}

// Opens a library whose structures match the headers. The handle is never closed.
void* OpenLibrary(const char* library, int major) {
    const std::string path = Path(library, major);
    void* handle = dlopen(path.c_str(), RTLD_NOW | RTLD_LOCAL);
    if (!handle) {
        const char* reason = dlerror();
        Log(MAJ_AUDIO_LOG_ERROR, "FFmpeg is not available: %s", reason ? reason : path.c_str());
        return nullptr;
    }
    using VersionFunction = unsigned (*)();
    const std::string symbol = std::string(library) + "_version";
    const auto version = reinterpret_cast<VersionFunction>(dlsym(handle, symbol.c_str()));
    const int actual = version ? static_cast<int>(AV_VERSION_MAJOR(version())) : 0;
    if (actual != major) {
        Log(MAJ_AUDIO_LOG_ERROR, "%s has the major version %d, but this library was built for %d", path.c_str(), actual, major);
        return nullptr;
    }
    return handle;
}

template <typename Function>
bool Resolve(void* handle, const char* name, Function* function) {
    *function = reinterpret_cast<Function>(dlsym(handle, name));
    if (!*function) {
        Log(MAJ_AUDIO_LOG_ERROR, "FFmpeg has no function %s", name);
    }
    return *function != nullptr;
}

bool Load(FfmpegLibrary* ffmpeg) {
    // Each library depends on those before it, which the loader then finds already open.
    void* avutil = OpenLibrary("avutil", LIBAVUTIL_VERSION_MAJOR);
    void* swresample = avutil ? OpenLibrary("swresample", LIBSWRESAMPLE_VERSION_MAJOR) : nullptr;
    void* avcodec = swresample ? OpenLibrary("avcodec", LIBAVCODEC_VERSION_MAJOR) : nullptr;
    void* avformat = avcodec ? OpenLibrary("avformat", LIBAVFORMAT_VERSION_MAJOR) : nullptr;
    if (!avformat) {
        return false;
    }
    bool complete = true;
#define MAJ_AUDIO_RESOLVE(library, name) complete = Resolve(library, #name, &ffmpeg->name) && complete;
#define MAJ_AUDIO_RESOLVE_AVUTIL(name) MAJ_AUDIO_RESOLVE(avutil, name)
#define MAJ_AUDIO_RESOLVE_SWRESAMPLE(name) MAJ_AUDIO_RESOLVE(swresample, name)
#define MAJ_AUDIO_RESOLVE_AVCODEC(name) MAJ_AUDIO_RESOLVE(avcodec, name)
#define MAJ_AUDIO_RESOLVE_AVFORMAT(name) MAJ_AUDIO_RESOLVE(avformat, name)
    MAJ_AUDIO_AVUTIL_FUNCTIONS(MAJ_AUDIO_RESOLVE_AVUTIL)
    MAJ_AUDIO_SWRESAMPLE_FUNCTIONS(MAJ_AUDIO_RESOLVE_SWRESAMPLE)
    MAJ_AUDIO_AVCODEC_FUNCTIONS(MAJ_AUDIO_RESOLVE_AVCODEC)
    MAJ_AUDIO_AVFORMAT_FUNCTIONS(MAJ_AUDIO_RESOLVE_AVFORMAT)
    return complete;
}

} // namespace

const FfmpegLibrary* GetFfmpeg() {
    static const FfmpegLibrary* const library = []() -> const FfmpegLibrary* {
        static FfmpegLibrary functions;
        return Load(&functions) ? &functions : nullptr;
    }();
    return library;
}

CodecParametersPointer CopyParameters(const AVCodecParameters& source) {
    CodecParametersPointer copy(GetFfmpeg()->avcodec_parameters_alloc());
    if (copy && GetFfmpeg()->avcodec_parameters_copy(copy.get(), &source) < 0) {
        copy.reset();
    }
    return copy;
}

} // namespace maj_audio
