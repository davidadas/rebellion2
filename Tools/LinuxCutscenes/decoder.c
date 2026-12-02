#include <gst/app/gstappsink.h>
#include <gst/video/video.h>
#include <string.h>

#define EXPORT __attribute__((visibility("default")))

typedef struct {
    const guint8 *pixels;
    gint width;
    gint height;
    gint byte_count;
} Frame;

typedef struct {
    GstElement *pipeline;
    GstAppSink *sink;
    GstBus *bus;
    GstSample *sample;
    GstVideoFrame frame;
    gboolean mapped;
    guint8 *packed_pixels;
    gsize packed_capacity;
} Cutscene;

static void release_frame(Cutscene *video)
{
    if (video->mapped) {
        gst_video_frame_unmap(&video->frame);
        video->mapped = FALSE;
    }
    if (video->sample) {
        gst_sample_unref(video->sample);
        video->sample = NULL;
    }
}

EXPORT void rebellion_cutscene_close(Cutscene *video)
{
    if (!video)
        return;

    release_frame(video);
    if (video->pipeline) {
        gst_element_set_state(video->pipeline, GST_STATE_NULL);
        gst_object_unref(video->pipeline);
    }
    if (video->bus)
        gst_object_unref(video->bus);
    if (video->sink)
        gst_object_unref(video->sink);
    g_free(video->packed_pixels);
    g_free(video);
}

EXPORT Cutscene *rebellion_cutscene_open(const char *uri, double volume, char *error, int capacity)
{
    GError *initialization_error = NULL;
    if (!gst_init_check(NULL, NULL, &initialization_error)) {
        g_strlcpy(error, initialization_error ? initialization_error->message : "GStreamer initialization failed.", capacity);
        g_clear_error(&initialization_error);
        return NULL;
    }

    Cutscene *video = g_new0(Cutscene, 1);
    video->pipeline = gst_element_factory_make("playbin", NULL);
    video->sink = GST_APP_SINK(gst_element_factory_make("appsink", NULL));
    if (!video->pipeline || !video->sink) {
        g_strlcpy(error, "The GStreamer playback or app plugin is unavailable.", capacity);
        rebellion_cutscene_close(video);
        return NULL;
    }
    gst_object_ref_sink(video->sink);
    video->bus = gst_element_get_bus(video->pipeline);

    GstCaps *caps = gst_caps_new_simple("video/x-raw", "format", G_TYPE_STRING, "RGBA", NULL);
    gst_app_sink_set_caps(video->sink, caps);
    gst_caps_unref(caps);
    gst_app_sink_set_max_buffers(video->sink, 1);
    gst_app_sink_set_drop(video->sink, TRUE);
    gst_app_sink_set_wait_on_eos(video->sink, FALSE);
    g_object_set(video->sink, "enable-last-sample", FALSE, NULL);
    g_object_set(video->pipeline, "uri", uri, "video-sink", video->sink, "volume", volume, NULL);

    if (gst_element_set_state(video->pipeline, GST_STATE_PLAYING) == GST_STATE_CHANGE_FAILURE) {
        g_strlcpy(error, "GStreamer could not start playback.", capacity);
        rebellion_cutscene_close(video);
        return NULL;
    }
    return video;
}

EXPORT void rebellion_cutscene_set_volume(Cutscene *video, double volume)
{
    g_object_set(video->pipeline, "volume", volume, NULL);
}

// The returned pixels remain valid until the next poll or close.
// Return -1 for an error, 0 while waiting, 1 for a frame, or 2 at end of stream.
EXPORT int rebellion_cutscene_poll(Cutscene *video, Frame *output, char *error, int capacity)
{
    release_frame(video);

    GstMessage *message = gst_bus_pop_filtered(video->bus, GST_MESSAGE_ERROR | GST_MESSAGE_EOS);
    if (message) {
        int result = 2;
        if (GST_MESSAGE_TYPE(message) == GST_MESSAGE_ERROR) {
            GError *playback_error = NULL;
            gst_message_parse_error(message, &playback_error, NULL);
            g_strlcpy(error, playback_error->message, capacity);
            g_clear_error(&playback_error);
            result = -1;
        }
        gst_message_unref(message);
        return result;
    }

    video->sample = gst_app_sink_try_pull_sample(video->sink, 0);
    if (!video->sample)
        return 0;

    GstVideoInfo info;
    if (!gst_video_info_from_caps(&info, gst_sample_get_caps(video->sample))
        || !gst_video_frame_map(&video->frame, &info, gst_sample_get_buffer(video->sample), GST_MAP_READ)) {
        g_strlcpy(error, "GStreamer could not read the decoded video frame.", capacity);
        return -1;
    }
    video->mapped = TRUE;
    gint width = GST_VIDEO_FRAME_WIDTH(&video->frame);
    gint height = GST_VIDEO_FRAME_HEIGHT(&video->frame);
    gint stride = GST_VIDEO_FRAME_PLANE_STRIDE(&video->frame, 0);
    const guint8 *pixels = GST_VIDEO_FRAME_PLANE_DATA(&video->frame, 0);
    if (!pixels || width <= 0 || height <= 0 || width > G_MAXINT / 4 / height) {
        g_strlcpy(error, "GStreamer returned invalid video dimensions.", capacity);
        return -1;
    }

    gint row_bytes = width * 4;
    gint byte_count = row_bytes * height;
    if (stride > -row_bytes && stride < row_bytes) {
        g_strlcpy(error, "GStreamer returned an invalid video row stride.", capacity);
        return -1;
    }
    if (stride != row_bytes) {
        if (video->packed_capacity < (gsize)byte_count) {
            guint8 *packed = g_try_realloc(video->packed_pixels, byte_count);
            if (!packed) {
                g_strlcpy(error, "Could not allocate a packed cutscene frame.", capacity);
                return -1;
            }
            video->packed_pixels = packed;
            video->packed_capacity = byte_count;
        }
        for (gint row = 0; row < height; row++)
            memcpy(video->packed_pixels + row * row_bytes, pixels + (gssize)row * stride, row_bytes);
        pixels = video->packed_pixels;
    }
    *output = (Frame){ pixels, width, height, byte_count };
    return 1;
}
