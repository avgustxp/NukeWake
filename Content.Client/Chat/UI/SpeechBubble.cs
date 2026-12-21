using System.Numerics;
using Content.Client._CMU14.ZLevels.Core;
using Content.Client.Chat.Managers;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Content.Shared.Speech;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.Chat.UI
{
    public abstract class SpeechBubble : Control
    {
        [Dependency] private readonly IEyeManager _eyeManager = default!;
        [Dependency] private readonly IEntityManager _entityManager = default!;
        [Dependency] protected readonly IConfigurationManager ConfigManager = default!;

        private readonly SharedTransformSystem _transformSystem;
        private readonly CMUClientZLevelsSystem _zLevels;

        public enum SpeechType : byte
        {
            Emote,
            Say,
            Whisper,
            Looc
        }

        /// <summary>
        ///     The total time a speech bubble stays on screen.
        /// </summary>
        private const float TotalTime = 4;

        /// <summary>
        ///     The amount of time at the end of the bubble's life at which it starts fading.
        /// </summary>
        private const float FadeTime = 0.25f;

        /// <summary>
        ///     The distance in world space to offset the speech bubble from the center of the entity.
        ///     i.e. greater -> higher above the mob's head.
        /// </summary>
        private const float EntityVerticalOffset = 0.5f;

        /// <summary>
        ///     The default maximum width for speech bubbles.
        /// </summary>
        public const float SpeechMaxWidth = 256;

        private readonly EntityUid _senderEntity;

        private float _timeLeft = TotalTime;

        public float VerticalOffset { get; set; }
        private float _verticalOffsetAchieved;

        public Vector2 ContentSize { get; private set; }

        private readonly List<BubbleTypewriter> _typewriters = new();

        // man down
        public event Action<EntityUid, SpeechBubble>? OnDied;

        public static SpeechBubble CreateSpeechBubble(SpeechType type, ChatMessage message, EntityUid senderEntity)
        {
            switch (type)
            {
                case SpeechType.Emote:
                    return new TextSpeechBubble(message, senderEntity, "emoteBox");

                case SpeechType.Say:
                    return new FancyTextSpeechBubble(message, senderEntity, "sayBox");

                case SpeechType.Whisper:
                    return new FancyTextSpeechBubble(message, senderEntity, "whisperBox");

                case SpeechType.Looc:
                    return new TextSpeechBubble(message, senderEntity, "emoteBox", Color.FromHex("#48d1cc"));

                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        public SpeechBubble(ChatMessage message, EntityUid senderEntity, string speechStyleClass, Color? fontColor = null)
        {
            IoCManager.InjectDependencies(this);
            _senderEntity = senderEntity;
            _transformSystem = _entityManager.System<SharedTransformSystem>();
            _zLevels = _entityManager.System<CMUClientZLevelsSystem>();

            // Use text clipping so new messages don't overlap old ones being pushed up.
            RectClipContent = true;

            var bubble = BuildBubble(message, speechStyleClass, fontColor);

            AddChild(bubble);

            ForceRunStyleUpdate();

            bubble.Measure(Vector2Helpers.Infinity);
            ContentSize = bubble.DesiredSize;
            _verticalOffsetAchieved = -ContentSize.Y;

            InitializeTypewriters();
        }

        protected abstract Control BuildBubble(ChatMessage message, string speechStyleClass, Color? fontColor = null);

        /// <summary>
        /// Registers a label whose text should be revealed one character at a time.
        /// </summary>
        protected void RegisterTypewriter(RichTextLabel label, FormattedMessage message)
        {
            var total = TypewriterHelper.CountRunes(message);
            if (total <= 0)
                return;

            _typewriters.Add(new BubbleTypewriter
            {
                Label = label,
                Message = message,
                Total = total,
                // Long messages speed up so they do not take longer than the cap.
                Speed = Math.Max(TypewriterHelper.CharsPerSecond, total / TypewriterHelper.MaxDuration),
            });
        }

        private void InitializeTypewriters()
        {
            if (_typewriters.Count == 0)
                return;

            var longest = 0f;
            foreach (var typewriter in _typewriters)
            {
                // Start with one character so the bubble never measures as completely empty.
                typewriter.Revealed = 1;
                typewriter.Progress = 1;
                typewriter.Label.SetMessage(TypewriterHelper.Truncate(typewriter.Message, 1));
                longest = Math.Max(longest, (typewriter.Total - 1) / typewriter.Speed);
            }

            // Do not cut the reveal short when the message is longer than the default bubble lifetime.
            _timeLeft = Math.Max(_timeLeft, longest + FadeTime + 0.5f);
        }

        private void AdvanceTypewriters(float deltaSeconds)
        {
            for (var i = _typewriters.Count - 1; i >= 0; i--)
            {
                var typewriter = _typewriters[i];
                typewriter.Elapsed += deltaSeconds;
                if (typewriter.Elapsed < TypewriterHelper.UpdateInterval)
                    continue;

                typewriter.Progress += typewriter.Elapsed * typewriter.Speed;
                typewriter.Elapsed = 0;
                var target = Math.Min((int) typewriter.Progress, typewriter.Total);
                if (target > typewriter.Revealed)
                {
                    typewriter.Revealed = target;
                    typewriter.Label.SetMessage(TypewriterHelper.Truncate(typewriter.Message, target));
                }

                if (typewriter.Revealed >= typewriter.Total)
                    _typewriters.RemoveAt(i);
            }
        }

        private void FinishTypewriters()
        {
            foreach (var typewriter in _typewriters)
                typewriter.Label.SetMessage(typewriter.Message);

            _typewriters.Clear();
        }

        private sealed class BubbleTypewriter
        {
            public RichTextLabel Label = default!;
            public FormattedMessage Message = default!;
            public int Total;
            public int Revealed;
            public float Progress;
            public float Elapsed;
            public float Speed;
        }

        // #Forge-Change-Start: the chat controller advances lifetime even when Visible=false,
        // because hidden controls do not receive FrameUpdate from the UI manager.
        public bool AdvanceLifetime(float frameTime)
        {
            _timeLeft -= frameTime;
            return _entityManager.Deleted(_senderEntity) || _timeLeft <= 0;
        }
        // #Forge-Change-End

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);

            // #Forge-Change: lifetime is advanced by ChatUIController, independently of visibility.
            if (_entityManager.Deleted(_senderEntity) || _timeLeft <= 0)
            {
                // Timer spawn to prevent concurrent modification exception.
                Timer.Spawn(0, Die);
                return;
            }

            AdvanceTypewriters(args.DeltaSeconds);

            // Lerp to our new vertical offset if it's been modified.
            if (MathHelper.CloseToPercent(_verticalOffsetAchieved - VerticalOffset, 0, 0.1))
            {
                _verticalOffsetAchieved = VerticalOffset;
            }
            else
            {
                _verticalOffsetAchieved = MathHelper.Lerp(_verticalOffsetAchieved, VerticalOffset, 10 * args.DeltaSeconds);
            }

            if (!_entityManager.TryGetComponent<TransformComponent>(_senderEntity, out var xform))
            {
                Modulate = Color.White.WithAlpha(0);
                return;
            }

            var zPassOffset = Vector2.Zero;
            if (xform.MapID != _eyeManager.CurrentMap &&
                !_zLevels.TryGetSpeechBubbleZOffset(_senderEntity, out zPassOffset, xform))
            {
                Modulate = Color.White.WithAlpha(0);
                return;
            }

            if (_timeLeft <= FadeTime)
            {
                // Update alpha if we're fading.
                Modulate = Color.White.WithAlpha(_timeLeft / FadeTime);
            }
            else
            {
                // Make opaque otherwise, because it might have been hidden before
                Modulate = Color.White;
            }

            var baseOffset = 0f;

           if (_entityManager.TryGetComponent<SpeechComponent>(_senderEntity, out var speech))
                baseOffset = speech.SpeechBubbleOffset;

            var offset = (-_eyeManager.CurrentEye.Rotation).ToWorldVec() * -(EntityVerticalOffset + baseOffset);
            var worldPos = _transformSystem.GetWorldPosition(xform) + offset - zPassOffset;

            var lowerCenter = _eyeManager.WorldToScreen(worldPos) / UIScale;
            var screenPos = lowerCenter - new Vector2(ContentSize.X / 2, ContentSize.Y + _verticalOffsetAchieved);
            // Round to nearest 0.5
            screenPos = (screenPos * 2).Rounded() / 2;
            LayoutContainer.SetPosition(this, screenPos);

            var height = MathF.Ceiling(MathHelper.Clamp(lowerCenter.Y - screenPos.Y, 0, ContentSize.Y));
            SetHeight = height;
        }

        private void Die()
        {
            if (Disposed)
            {
                return;
            }

            OnDied?.Invoke(_senderEntity, this);
        }

        /// <summary>
        ///     Causes the speech bubble to start fading IMMEDIATELY.
        /// </summary>
        public void FadeNow()
        {
            // Do not force-fade a bubble that is still typing; show the full line first.
            FinishTypewriters();

            if (_timeLeft > FadeTime)
            {
                _timeLeft = FadeTime;
            }
        }

        protected FormattedMessage FormatSpeech(string message, Color? fontColor = null)
        {
            var msg = new FormattedMessage();
            if (fontColor != null)
                msg.PushColor(fontColor.Value);
            msg.AddMarkup(message);
            return msg;
        }

        protected FormattedMessage ExtractAndFormatSpeechSubstring(ChatMessage message, string tag, Color? fontColor = null)
        {
            return FormatSpeech(SharedChatSystem.GetStringInsideTag(message, tag), fontColor);
        }

    }

    public sealed class TextSpeechBubble : SpeechBubble
    {
        public TextSpeechBubble(ChatMessage message, EntityUid senderEntity, string speechStyleClass, Color? fontColor = null)
            : base(message, senderEntity, speechStyleClass, fontColor)
        {
        }

        protected override Control BuildBubble(ChatMessage message, string speechStyleClass, Color? fontColor = null)
        {
            var label = new RichTextLabel
            {
                MaxWidth = SpeechMaxWidth,
            };

            var formatted = FormatSpeech(message.WrappedMessage, fontColor);
            label.SetMessage(formatted);
            RegisterTypewriter(label, formatted);

            var panel = new PanelContainer
            {
                StyleClasses = { "speechBox", speechStyleClass },
                Children = { label },
                ModulateSelfOverride = Color.White.WithAlpha(0.75f)
            };

            return panel;
        }
    }

    public sealed class FancyTextSpeechBubble : SpeechBubble
    {

        public FancyTextSpeechBubble(ChatMessage message, EntityUid senderEntity, string speechStyleClass, Color? fontColor = null)
            : base(message, senderEntity, speechStyleClass, fontColor)
        {
        }

        protected override Control BuildBubble(ChatMessage message, string speechStyleClass, Color? fontColor = null)
        {
            if (!ConfigManager.GetCVar(CCVars.ChatEnableFancyBubbles))
            {
                var label = new RichTextLabel
                {
                    MaxWidth = SpeechMaxWidth
                };

                var formatted = ExtractAndFormatSpeechSubstring(message, "BubbleContent", fontColor);
                label.SetMessage(formatted);
                RegisterTypewriter(label, formatted);

                var unfanciedPanel = new PanelContainer
                {
                    StyleClasses = { "speechBox", speechStyleClass },
                    Children = { label },
                    ModulateSelfOverride = Color.White.WithAlpha(0.75f)
                };
                return unfanciedPanel;
            }

            var bubbleHeader = new RichTextLabel
            {
                Margin = new Thickness(1, 1, 1, 1)
            };

            var bubbleContent = new RichTextLabel
            {
                MaxWidth = SpeechMaxWidth,
                Margin = new Thickness(2, 6, 2, 2),
                StyleClasses = { "bubbleContent" }
            };

            //We'll be honest. *Yes* this is hacky. Doing this in a cleaner way would require a bottom-up refactor of how saycode handles sending chat messages. -Myr
            var headerMessage = ExtractAndFormatSpeechSubstring(message, "BubbleHeader", fontColor);
            var contentMessage = ExtractAndFormatSpeechSubstring(message, "BubbleContent", fontColor);
            bubbleHeader.SetMessage(headerMessage);
            bubbleContent.SetMessage(contentMessage);
            RegisterTypewriter(bubbleContent, contentMessage);

            //As for below: Some day this could probably be converted to xaml. But that is not today. -Myr
            var mainPanel = new PanelContainer
            {
                StyleClasses = { "speechBox", speechStyleClass },
                Children = { bubbleContent },
                ModulateSelfOverride = Color.White.WithAlpha(0.75f),
                HorizontalAlignment = HAlignment.Center,
                VerticalAlignment = VAlignment.Bottom,
                Margin = new Thickness(4, 14, 4, 2)
            };

            var headerPanel = new PanelContainer
            {
                StyleClasses = { "speechBox", speechStyleClass },
                Children = { bubbleHeader },
                ModulateSelfOverride = Color.White.WithAlpha(ConfigManager.GetCVar(CCVars.ChatFancyNameBackground) ? 0.75f : 0f),
                HorizontalAlignment = HAlignment.Center,
                VerticalAlignment = VAlignment.Top
            };

            var panel = new PanelContainer
            {
                Children = { mainPanel, headerPanel }
            };

            return panel;
        }
    }
}
