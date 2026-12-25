#[compute]
#version 450

// Scales the finished viewport to the encoder size, like the original CommandBuffer.Blit.
layout(local_size_x = 8, local_size_y = 8, local_size_z = 1) in;

layout(set = 0, binding = 0) uniform sampler2D source;
layout(rgba8, set = 0, binding = 1) uniform restrict writeonly image2D target;

void main() {
    ivec2 size = imageSize(target);
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    if (pixel.x >= size.x || pixel.y >= size.y) {
        return;
    }
    imageStore(target, pixel, textureLod(source, (vec2(pixel) + 0.5) / vec2(size), 0.0));
}
