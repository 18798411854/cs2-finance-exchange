const path = require("path");

/**
 * Offline measurement bundle.
 *
 * Bundles the REAL panel components (not a copy) together with a tiny fake
 * `cs2/api`, so a real Chromium layout engine can measure actual pixels.
 * React is bundled here on purpose (the game build externalises it).
 */

// <repo>\ui\node_modules -- shared dependency tree, same as the game build.
// __dirname = <repo>\subprojects\NaturalDisaster\tools\panel-measure
// 因此到仓库根是**四级**（比 ExchangeExtension\ui 深一层）。
const SHARED_MODULES = path.resolve(__dirname, "..", "..", "..", "..", "ui", "node_modules");

// 公共层（shared/format、shared/ErrorBoundary、shared/panelStore）在主模组 ui\src 下，
// 四个 UI 共用一份；离线包必须把它加进 resolve.modules 才能解析 `shared/*`。
const SHARED_SRC = path.resolve(__dirname, "..", "..", "..", "..", "ui", "src");

// 本文件在 tools\panel-measure\ 下，向上找不到 node_modules，
// 因此插件必须按**绝对路径** require 共享依赖树（否则 webpack-cli 报 MODULE_NOT_FOUND）。
const MiniCssExtractPlugin = require(path.join(SHARED_MODULES, "mini-css-extract-plugin"));

module.exports = {
  mode: "development",
  devtool: false,
  stats: "errors-warnings",
  entry: {
    measure: path.join(__dirname, "entry.tsx"),
  },
  output: {
    path: path.join(__dirname, "build"),
    filename: "[name].js",
    clean: true,
  },
  module: {
    rules: [
      {
        test: /\.tsx?$/,
        use: {
          loader: "ts-loader",
          options: {
            configFile: path.join(__dirname, "tsconfig.json"),
            transpileOnly: true,
          },
        },
        exclude: /node_modules/,
      },
      {
        test: /\.s?css$/,
        include: path.resolve(__dirname, "..", "..", "ui", "src"),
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
        ],
      },
    ],
  },
  resolve: {
    extensions: [".tsx", ".ts", ".js"],
    modules: [SHARED_MODULES, SHARED_SRC, path.resolve(__dirname, "..", "..", "ui", "src"), "node_modules"],
    alias: {
      // 把游戏的绑定层换成测量替身（只影响这个离线包）。
      "cs2/api": path.join(__dirname, "cs2-api-stub.tsx"),
      "cs2/modding": path.join(__dirname, "cs2-modding-stub.tsx"),
    },
  },
  resolveLoader: {
    modules: [SHARED_MODULES, "node_modules"],
  },
  plugins: [new MiniCssExtractPlugin({ filename: "[name].css" })],
};
