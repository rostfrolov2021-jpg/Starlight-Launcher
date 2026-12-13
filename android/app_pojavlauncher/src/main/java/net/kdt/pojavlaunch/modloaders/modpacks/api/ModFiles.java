package net.kdt.pojavlaunch.modloaders.modpacks.api;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import net.kdt.pojavlaunch.modloaders.modpacks.models.ModDetail;
import net.kdt.pojavlaunch.modloaders.modpacks.models.ModItem;
import java.io.IOException;
import java.net.URI;
import java.util.ArrayList;
import java.util.List;

/** Keep the primary JAR, its hash and loader label together when filtering a release. */
public final class ModFiles {
    private ModFiles() {}

    public static String fileName(String project, String url) throws IOException {
        try {
            URI uri = URI.create(url);
            String path = uri.getPath();
            if (!"https".equals(uri.getScheme()) || !"cdn.modrinth.com".equals(uri.getHost())
                    || uri.getUserInfo() != null || uri.getPort() != -1 || path == null
                    || !project.matches("[A-Za-z0-9]+") || !path.startsWith("/data/" + project + "/versions/")
                    || !path.matches("/data/[^/]+/versions/[^/.][^/]*/[^/]+")
                    || uri.getRawPath().toLowerCase(java.util.Locale.ROOT).contains("%2f"))
                throw new IOException("Unexpected Modrinth artifact");
            String name = path.substring(path.lastIndexOf('/') + 1);
            if (!name.endsWith(".jar") || name.startsWith(".") || name.contains("\\")
                    || name.length() > 220 || name.matches("(?s).*[\\p{Cntrl}].*"))
                throw new IOException("Invalid mod filename");
            return name;
        } catch (IllegalArgumentException ex) {
            throw new IOException("Invalid mod URL", ex);
        }
    }

    static ModDetail versions(ModItem item, JsonArray releases) {
        List<String> labels = new ArrayList<>(), games = new ArrayList<>(),
                urls = new ArrayList<>(), hashes = new ArrayList<>();
        for (JsonElement element : releases) {
            JsonObject release = element.getAsJsonObject();
            JsonArray versions = release.getAsJsonArray("game_versions");
            JsonArray files = release.getAsJsonArray("files");
            if (versions == null || versions.size() == 0 || files == null || files.size() == 0) continue;
            String filter = item.minecraftFilter;
            String game = versions.get(versions.size() - 1).getAsString();
            if (filter != null && !filter.isEmpty()) {
                boolean matches = false;
                for (JsonElement version : versions) if (filter.equals(version.getAsString())) matches = true;
                if (!matches) continue;
                game = filter;
            }
            JsonObject file = null;
            for (JsonElement candidate : files) {
                JsonObject value = candidate.getAsJsonObject();
                if (files.size() == 1 || (value.has("primary") && value.get("primary").getAsBoolean())) {
                    file = value;
                    break;
                }
            }
            if (file == null || !file.has("url") || !file.has("hashes")) continue;
            String url = file.get("url").getAsString();
            try { fileName(item.id, url); } catch (IOException invalid) { continue; }
            JsonElement sha1 = file.getAsJsonObject("hashes").get("sha1");
            if (sha1 == null || sha1.isJsonNull() || !sha1.getAsString().matches("[a-fA-F0-9]{40}")) continue;
            StringBuilder label = new StringBuilder(release.get("name").getAsString());
            if (release.has("loaders")) for (JsonElement loader : release.getAsJsonArray("loaders"))
                label.append(" · ").append(loader.getAsString());
            labels.add(label.toString());
            games.add(game);
            urls.add(url);
            hashes.add(sha1.getAsString());
        }
        return new ModDetail(item, labels.toArray(new String[0]), games.toArray(new String[0]),
                urls.toArray(new String[0]), hashes.toArray(new String[0]));
    }
}
