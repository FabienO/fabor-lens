# On-device translator (planned)

A fifth translator that runs on the PC itself: no key, no monthly allowance, no rate limits, and the text never leaves the machine. It works with or without an internet connection, so it is called **On-device**, not "offline".

Status: a first version works and is covered by a test that downloads a real model and checks real translations in the GitHub build.

What exists now:

- Japanese, Chinese, Korean, French, German, Spanish, Italian and Russian into English.
- The model downloads automatically the first time the translator is used, with progress in the status line.
- Each model is pinned to an exact version and verified against a checksum after download; a mismatch is deleted, never run. `FaborLens.exe --model-digests file.txt` regenerates the pinned values when moving to newer models.
- The decoder reuses its cached state between steps.
- On a 4-core build machine: about 5 seconds to download and load, then roughly 0.15 seconds per short text block.

- Settings lists the models with their sizes, and has Download and Remove buttons.

Still to do, in order: translating into languages other than English, and batching several texts through the model at once for more speed.

The rest of this page is the original plan.

## What the user would see

- In Settings, Translate, a new choice: **On-device** — "No key or limits. Private. Downloads a language model once."
- Choosing it for a language pair that is not on the PC yet offers a download (roughly 50 to 300 MB per pair, depending on the model) with a progress bar. Models are kept in `%LOCALAPPDATA%\FaborLens\models`.
- It joins the automatic fallback order, so it can take over when an online translator is busy, and can be the first choice for people who want nothing sent anywhere.
- Quality is below DeepL and Claude, and it is weakest on short labels with no context. Speed on a modern CPU should be well under a second for a typical area.

## How it would work

| Piece | Choice | Why |
|---|---|---|
| Models | OPUS-MT (Marian) models, one per language pair, in ONNX form | Small, permissively licensed, and already published as ONNX on Hugging Face (for example `Xenova/opus-mt-ja-en`) |
| Running them | ONNX Runtime (`Microsoft.ML.OnnxRuntime`, CPU) | Maintained by Microsoft, no Python needed, one NuGet package |
| Splitting text into tokens | SentencePiece, through `Microsoft.ML.Tokenizers`, then the model's own `vocab.json` to turn pieces into ids | Marian models are tokenised this way |
| Decoding | Greedy search with the merged decoder (reusing its cached state), capped at a sensible length | Simple and fast; beam search can come later if quality needs it |

It would implement the existing `ITranslator` interface, so the cache, usage meter, fallback and status line all work without changes.

## Build plan

1. **Prove it in the GitHub build.** A test that downloads one model, translates a known Japanese sentence and checks the English. This is how it can be developed without a Windows PC to hand, and it guards against regressions later.
2. `OnDeviceTranslator`: tokenise, run the encoder once, loop the decoder, detokenise. Batch several texts per run.
3. `ModelStore`: the list of supported pairs, download with progress and a SHA-256 check, storage and removal.
4. Settings UI: the new choice, the download prompt and progress, and a "Downloaded models" list with sizes and a Remove button.
5. Docs, and a note in "Security and privacy" that a model download contacts huggingface.co.

## Open questions to settle first

- **Licences.** OPUS-MT models are generally CC-BY 4.0, which needs attribution in the app and README. Each model's licence must be checked before it is listed.
- **Sizes.** Full-precision and quantised (smaller, slightly worse) versions exist. The quantised sizes and their quality on Japanese need measuring.
- **Which pairs.** Japanese, Chinese and Korean to English first. Pairs with no direct model would need to go through English, which doubles the time and loses quality.
- **Installer size.** ONNX Runtime adds roughly 15 to 20 MB to the installer. Models are never bundled.
- **Hosting.** Downloading straight from Hugging Face is simplest; mirroring the chosen models as GitHub release assets would remove the dependency.
