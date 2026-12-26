#include "PreludeTagFile.h"

#include <memory>
#include <mutex>
#include <string>

#ifdef _WIN32
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <chrono>
#include <condition_variable>
#include <set>
#endif

#include <taglib/fileref.h>
#include <taglib/flacfile.h>
#include <taglib/id3v2framefactory.h>
#include <taglib/mp4file.h>
#include <taglib/mpegfile.h>
#include <taglib/oggfile.h>
#include <taglib/tpropertymap.h>

static const char *const kFrontCoverType = "Front Cover";

static bool IsFrontCover(const TagLib::VariantMap &picture) {
    return picture.value("pictureType").value<TagLib::String>() == kFrontCoverType;
}

/// Whether a picture's type says nothing about what it shows, or its format has no picture types (such as MP4).
static bool IsUntypedPicture(const TagLib::VariantMap &picture) {
    const auto type = picture.value("pictureType").value<TagLib::String>();
    return type.isEmpty() || type == "Other";
}

static TagLib::String ToTagLibString(const char *string) {
    return TagLib::String(string, TagLib::String::UTF8);
}

static const char *ImageMimeType(const unsigned char *bytes, size_t length) {
    if (length >= 8 && bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G') {
        return "image/png";
    }
    if (length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) {
        return "image/jpeg";
    }
    if (length >= 6 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F') {
        return "image/gif";
    }
    if (length >= 2 && bytes[0] == 'B' && bytes[1] == 'M') {
        return "image/bmp";
    }
    return "image/jpeg";
}

#ifdef _WIN32
// Windows refuses a second open of a file that is open for writing, so opens of one path take turns.
static std::mutex openPathsMutex;
static std::condition_variable openPathsChanged;
static std::set<std::wstring> openPaths;

static std::wstring PathKey(std::wstring path) {
    CharLowerBuffW(path.data(), static_cast<DWORD>(path.size()));
    return path;
}
#endif

struct PreludeTagFile {
#ifdef _WIN32
    std::wstring path;
    bool holdsPath = false;

    void claimPath() {
        const std::wstring key = PathKey(path);
        std::unique_lock<std::mutex> lock(openPathsMutex);
        holdsPath = openPathsChanged.wait_for(lock, std::chrono::seconds(5), [&] { return openPaths.count(key) == 0; });
        if (holdsPath) {
            openPaths.insert(key);
        }
    }

    ~PreludeTagFile() {
        fileRef.reset();
        if (holdsPath) {
            {
                std::lock_guard<std::mutex> lock(openPathsMutex);
                openPaths.erase(PathKey(path));
            }
            openPathsChanged.notify_all();
        }
    }
#else
    std::string path;
#endif
    std::unique_ptr<TagLib::FileRef> fileRef;
    TagLib::PropertyMap properties;
    TagLib::StringList unsupported;
    TagLib::ByteVector cover;

    /// Opens the file again. Closing the previous FileRef flushes TagLib's buffered writes to disk,
    /// so other readers see the saved tags immediately.
    bool reopen() {
        try {
            fileRef.reset();
            fileRef = std::make_unique<TagLib::FileRef>(TagLib::FileName(path.c_str()), false);
            if (fileRef->isNull()) {
                return false;
            }
            properties = fileRef->properties();
            return true;
        } catch (...) {
            return false;
        }
    }
};

PreludeTagFile *prelude_tag_file_open(const char *path) {
    static std::once_flag once;
    std::call_once(once, [] {
        // Files are saved as ID3v2.4, which supports UTF-8 text frames.
        TagLib::ID3v2::FrameFactory::instance()->setDefaultTextEncoding(TagLib::String::UTF8);
    });
    auto file = std::make_unique<PreludeTagFile>();
#ifdef _WIN32
    const int length = MultiByteToWideChar(CP_UTF8, 0, path, -1, nullptr, 0);
    if (length <= 0) {
        return nullptr;
    }
    file->path.resize(static_cast<size_t>(length - 1));
    MultiByteToWideChar(CP_UTF8, 0, path, -1, file->path.data(), length);
    file->claimPath();
#else
    file->path = path;
#endif
    if (!file->reopen()) {
        return nullptr;
    }
    return file.release();
}

void prelude_tag_file_close(PreludeTagFile *file) {
    delete file;
}

void prelude_tag_file_properties(PreludeTagFile *file, void *context, PreludeStringSink sink) {
    for (const auto &[key, values] : file->properties) {
        const std::string keyString = key.to8Bit(true);
        if (values.isEmpty()) {
            sink(context, keyString.c_str(), nullptr);
        }
        for (const auto &value : values) {
            sink(context, keyString.c_str(), value.to8Bit(true).c_str());
        }
    }
}

void prelude_tag_file_unsupported_properties(PreludeTagFile *file, void *context, PreludeStringSink sink) {
    for (const auto &key : file->unsupported) {
        sink(context, key.to8Bit(true).c_str(), nullptr);
    }
}

bool prelude_tag_file_uses_separate_totals(PreludeTagFile *file) {
    TagLib::File *tagFile = file->fileRef->file();
    return dynamic_cast<TagLib::FLAC::File *>(tagFile) != nullptr ||
           dynamic_cast<TagLib::Ogg::File *>(tagFile) != nullptr;
}

void prelude_tag_file_set_values(PreludeTagFile *file, const char *key, const char *const *values, size_t count) {
    const TagLib::String tagLibKey = ToTagLibString(key);
    if (values == nullptr || count == 0) {
        file->properties.erase(tagLibKey);
        return;
    }
    TagLib::StringList list;
    for (size_t index = 0; index < count; index++) {
        list.append(ToTagLibString(values[index]));
    }
    file->properties.replace(tagLibKey, list);
}

// MARK: - Pictures

const void *prelude_tag_file_front_cover(PreludeTagFile *file, size_t *length) {
    *length = 0;
    try {
        const auto pictures = file->fileRef->complexProperties("PICTURE");
        if (pictures.isEmpty()) {
            return nullptr;
        }
        const TagLib::VariantMap *chosen = &pictures.front();
        for (const auto &picture : pictures) {
            if (IsFrontCover(picture)) {
                chosen = &picture;
                break;
            }
        }
        file->cover = chosen->value("data").value<TagLib::ByteVector>();
        if (file->cover.isEmpty()) {
            return nullptr;
        }
        *length = file->cover.size();
        return file->cover.data();
    } catch (...) {
        return nullptr;
    }
}

void prelude_tag_file_set_front_cover(PreludeTagFile *file, const void *bytes, size_t length) {
    try {
        const auto existing = file->fileRef->complexProperties("PICTURE");
        bool hasFrontCover = false;
        for (const auto &picture : existing) {
            if (IsFrontCover(picture)) {
                hasFrontCover = true;
            }
        }
        const bool addsCover = bytes != nullptr && length > 0;

        TagLib::List<TagLib::VariantMap> pictures;
        bool isFirst = true;
        for (const auto &picture : existing) {
            bool isFrontCover;
            if (hasFrontCover) {
                isFrontCover = IsFrontCover(picture);
            } else {
                // The first picture is shown as the cover. Adding a cover keeps it if it's typed, such as a back cover
                isFrontCover = isFirst && (!addsCover || IsUntypedPicture(picture));
            }
            isFirst = false;
            if (!isFrontCover) {
                pictures.append(picture);
            }
        }

        if (addsCover) {
            TagLib::VariantMap picture;
            picture.insert("data", TagLib::ByteVector(static_cast<const char *>(bytes),
                                                      static_cast<unsigned int>(length)));
            picture.insert("mimeType", TagLib::String(ImageMimeType(static_cast<const unsigned char *>(bytes),
                                                                    length)));
            picture.insert("description", TagLib::String());
            picture.insert("pictureType", TagLib::String(kFrontCoverType));
            pictures.prepend(picture);
        }
        file->fileRef->setComplexProperties("PICTURE", pictures);
    } catch (...) {
    }
}

// MARK: - Saving

bool prelude_tag_file_save(PreludeTagFile *file) {
    try {
        const auto unsupported = file->fileRef->setProperties(file->properties);
        file->unsupported.clear();
        for (const auto &[key, values] : unsupported) {
            file->unsupported.append(key);
        }

        if (auto *mpegFile = dynamic_cast<TagLib::MPEG::File *>(file->fileRef->file())) {
            // Write ID3v2.4, and only update ID3v1 and APE tags if the file already has them
            int tags = TagLib::MPEG::File::ID3v2;
            if (mpegFile->hasID3v1Tag()) {
                tags |= TagLib::MPEG::File::ID3v1;
            }
            if (mpegFile->hasAPETag()) {
                tags |= TagLib::MPEG::File::APE;
            }
            const bool saved = mpegFile->save(tags, TagLib::File::StripNone, TagLib::ID3v2::v4,
                                              TagLib::File::DoNotDuplicate);
            return file->reopen() && saved;
        }
        const bool saved = file->fileRef->save();
        return file->reopen() && saved;
    } catch (...) {
        return false;
    }
}

bool prelude_tag_file_remove_all_tags(PreludeTagFile *file) {
    try {
        TagLib::File *tagFile = file->fileRef->file();
        bool removed;
        if (auto *mpegFile = dynamic_cast<TagLib::MPEG::File *>(tagFile)) {
            removed = mpegFile->strip(TagLib::MPEG::File::AllTags);
        } else if (auto *mp4File = dynamic_cast<TagLib::MP4::File *>(tagFile)) {
            removed = mp4File->strip();
        } else if (auto *flacFile = dynamic_cast<TagLib::FLAC::File *>(tagFile)) {
            flacFile->strip(TagLib::FLAC::File::AllTags);
            flacFile->removePictures();
            removed = flacFile->save();
        } else {
            for (const auto &key : file->fileRef->complexPropertyKeys()) {
                file->fileRef->setComplexProperties(key, {});
            }
            file->fileRef->setProperties(TagLib::PropertyMap());
            removed = file->fileRef->save();
        }
        return file->reopen() && removed;
    } catch (...) {
        return false;
    }
}

void prelude_tag_supported_extensions(void *context, PreludeStringSink sink) {
    for (const auto &extension : TagLib::FileRef::defaultFileExtensions()) {
        sink(context, extension.to8Bit(true).c_str(), nullptr);
    }
}
