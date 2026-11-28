const path = require("path");

/**
 * Offline layout-audit bundle for the MAIN exchange UI.
 *
 * Why: "text overlapping / squeezed / bad layout" must be proven with real
 * pixels, not guessed from row heights. This bundles the REAL panel components
 * (ExchangeApp.tsx + styles.css with the SAME css-loader module hashing as the
 * game build) together with tiny stand-ins for `cs2/api`, `cs2/l10n`, `cs2/ui`,
 * so that a real Chromium layout engine can measure every panel/block.
 *
 * React is bundled on purpose (the game build externalises it).
 *
 * __dirname = <repo>\ui\tools\panel-measure  ⇒  the shared dependency tree
 * (the same one the game build uses) is two levels up: <repo>\ui\node_modules.
 */

const NODE_MODULES = path.resolve(__dirname, "..", "..", "node_modules");
const UI_SRC = path.resolve(__dirname, "..", "..", "src");

const MiniCssExtractPlugin = require(path.join(NODE_MODULES, "mini-css-extract-plugin"));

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
        include: UI_SRC,
        use: [
          MiniCssExtractPlugin.loader,
          {
            loader: "css-loader",
            options: {
              url: true,
              importLoaders: 1,
              modules: {
                exportLocalsConvention: "camelCase",
                // 与 webpack.config.js（游戏构建）逐字一致 ⇒ 产物里的 class 哈希就是真实的。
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
    modules: [NODE_MODULES, UI_SRC, "node_modules"],
    alias: {
      // 只替换离线包里的游戏绑定层，不改动产品代码。
      "cs2/api": path.join(__dirname, "cs2-api-stub.tsx"),
      "cs2/l10n": path.join(__dirname, "cs2-l10n-stub.ts"),
      "cs2/ui": path.join(__dirname, "cs2-ui-stub.tsx"),
    },
  },
  resolveLoader: {
    modules: [NODE_MODULES, "node_modules"],
  },
  plugins: [new MiniCssExtractPlugin({ filename: "[name].css" })],
};
