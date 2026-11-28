const path = require("path");
const fs = require("fs");
const MOD = require("./mod.json");
const MiniCssExtractPlugin = require("mini-css-extract-plugin");
const { CSSPresencePlugin } = require("../ui/tools/css-presence");
const TerserPlugin = require("terser-webpack-plugin");

const USER_DATA = process.env.CSII_USERDATAPATH;
const OUTPUT_DIR = USER_DATA
  ? path.join(USER_DATA, "Mods", MOD.id)
  : path.resolve(__dirname, "..", "dist", MOD.id);

// 与主模组共用的公共层（`shared/panelStore` 等）：直接指向 <仓库根>\ui\src，
// 避免把同一份实现复制到每个子工程。
const SHARED_SRC = path.resolve(__dirname, "..", "ui", "src");

module.exports = {
  mode: "production",
  stats: "errors-warnings",
  entry: {
    [MOD.id]: "./src/index.tsx",
  },
  externalsType: "window",
  externals: {
    react: "React",
    "react-dom": "ReactDOM",
    "cs2/modding": "cs2/modding",
    "cs2/api": "cs2/api",
    "cs2/bindings": "cs2/bindings",
    "cs2/l10n": "cs2/l10n",
    "cs2/ui": "cs2/ui",
    "cs2/input": "cs2/input",
    "cs2/utils": "cs2/utils",
    "cohtml/cohtml": "cohtml/cohtml",
  },
  module: {
    rules: [
      {
        test: /\.tsx?$/,
        use: "ts-loader",
        exclude: /node_modules/,
      },
      {
        test: /\.s?css$/,
        include: path.join(__dirname, "src"),
        use: [
          MiniCssExtractPlugin.loader,
          {
            loader: "css-loader",
            options: {
              url: true,
              importLoaders: 1,
              modules: {
                exportLocalsConvention: "camelCase",
                localIdentName: "[local]_[hash:base64:3]",
              },
            },
          },
          {
            loader: "sass-loader",
            options: {
              api: "modern",
            },
          },
        ],
      },
      {
        test: /\.(png|jpe?g|gif|svg)$/i,
        type: "asset/resource",
        generator: {
          filename: "images/[name][ext][query]",
        },
      },
    ],
  },
  resolve: {
    extensions: [".tsx", ".ts", ".js"],
    // `shared/*` ⇒ 主模组 ui\src\shared（四个 UI 共用的公共层，见 UI 合并 T1）
    modules: ["node_modules", SHARED_SRC, path.join(__dirname, "src")],
    alias: {
      "mod.json": path.resolve(__dirname, "mod.json"),
    },
  },
  output: {
    path: OUTPUT_DIR,
    library: {
      type: "module",
    },
    publicPath: "coui://ui-mods/",
  },
  optimization: {
    minimize: true,
    minimizer: [
      new TerserPlugin({
        extractComments: {
          banner: () => `
 * Cities: Skylines II UI Module
 *
 * Id: ${MOD.id}
 * Author: ${MOD.author}
 * Version: ${MOD.version}
 * Dependencies: ${(MOD.dependencies || []).join(",")}
`,
        },
      }),
    ],
  },
  experiments: {
    outputModule: true,
  },
  plugins: [
    new MiniCssExtractPlugin(),
    new CSSPresencePlugin(),
    {
      apply(compiler) {
        compiler.hooks.afterEmit.tap("CopyModJson", () => {
          fs.mkdirSync(OUTPUT_DIR, { recursive: true });
          fs.copyFileSync(
            path.join(__dirname, "mod.json"),
            path.join(OUTPUT_DIR, "mod.json"),
          );
        });
      },
    },
  ],
};
