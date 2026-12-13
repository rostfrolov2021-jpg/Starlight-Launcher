import java.util.function.Function;

/** Loaded by LWJGL in the game JVM. Keep older Pojav JNI modules under their original names. */
public final class StarlightNatives implements Function<String, String> {
    @Override public String apply(String name) {
        switch (name) {
            case "lwjgl":
            case "lwjgl_opengl":
            case "lwjgl_stb":
            case "lwjgl_vma":
                return "starlight343" + name.substring("lwjgl".length());
            default:
                return name;
        }
    }
}
