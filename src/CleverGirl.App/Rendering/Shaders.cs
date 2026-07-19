namespace CleverGirl.App.Rendering;

public static class Shaders
{
    public const string BoxVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;      // unit cube [-0.5, 0.5]
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec3 iCenter;
        layout(location = 3) in vec3 iSize;
        layout(location = 4) in vec4 iColor;
        layout(location = 5) in float iEmissive;

        uniform mat4 uViewProj;

        out vec3 vLocal;
        out vec3 vNormal;
        out vec3 vWorld;
        out vec4 vColor;
        out float vEmissive;

        void main() {
            vec3 world = iCenter + aPos * iSize;
            vLocal = aPos;
            vNormal = aNormal;
            vWorld = world;
            vColor = iColor;
            vEmissive = iEmissive;
            gl_Position = uViewProj * vec4(world, 1.0);
        }
        """;

    public const string BoxFs = """
        #version 330 core
        in vec3 vLocal;
        in vec3 vNormal;
        in vec3 vWorld;
        in vec4 vColor;
        in float vEmissive;

        uniform vec3 uCamPos;
        uniform float uTime;

        out vec4 FragColor;

        void main() {
            // faux hemisphere light from above plus a touch from the camera side
            float ndl = max(dot(vNormal, normalize(vec3(0.25, 1.0, -0.35))), 0.0);
            float lit = 0.28 + 0.62 * ndl;

            // edge glow: on a face, one local distance is ~0; near an edge a second one
            // is small too, so glow where the second-smallest face distance is tiny
            vec3 s = 0.5 - abs(vLocal);
            float m2 = min(max(s.x, min(s.y, s.z)),
                       min(max(s.y, min(s.x, s.z)),
                           max(s.z, min(s.x, s.y))));
            float edge = 1.0 - smoothstep(0.01, 0.07, m2);

            vec3 base = vColor.rgb * lit;
            vec3 glow = vColor.rgb * (edge * (0.9 + vEmissive) + vEmissive * 0.35);
            float pulse = 1.0 + 0.35 * vEmissive * sin(uTime * 4.0);
            vec3 color = base + glow * pulse;

            // distance fog toward the void
            float dist = distance(vWorld, uCamPos);
            float fog = exp(-dist / 420.0);
            color *= fog;

            FragColor = vec4(color, vColor.a);
        }
        """;

    public const string WireVs = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 aColor;
        uniform mat4 uViewProj;
        out vec4 vColor;
        out vec3 vWorld;
        void main() {
            vColor = aColor;
            vWorld = aPos;
            gl_Position = uViewProj * vec4(aPos, 1.0);
        }
        """;

    public const string WireFs = """
        #version 330 core
        in vec4 vColor;
        in vec3 vWorld;
        uniform vec3 uCamPos;
        out vec4 FragColor;
        void main() {
            float fog = exp(-distance(vWorld, uCamPos) / 420.0);
            FragColor = vec4(vColor.rgb * fog, vColor.a);
        }
        """;
}
